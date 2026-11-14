using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using SealedGod.Wfc.Validation;
using SealedGod.Wfc.Analysis;

namespace SealedGod.Wfc.Generation
{
    public enum GenerationMode { Local, Validated, Connected, FullyConnected, RoomConnected }
    public sealed class CourseAttempt
    {
        public AttemptResult Wfc { get; }
        public GlobalValidationResult? Assessment { get; }
        public bool Accepted { get; }
        public double AssessmentMilliseconds { get; }
        public CorridorAnalysisResult? CorridorAssessment { get; }
        private readonly string? additionalReason;
        public string? RejectionReason => Accepted ? null : Wfc.FailureReason ?? additionalReason ?? string.Join(" ", Assessment!.Failures);
        internal CourseAttempt(AttemptResult raw, GlobalValidationResult? assessment, bool accepted, double ms, string? additionalReason = null, CorridorAnalysisResult? topology = null)
        { Wfc = raw; Assessment = assessment; Accepted = accepted; AssessmentMilliseconds = ms; this.additionalReason = additionalReason; CorridorAssessment = topology; }
    }
    public sealed class CourseGenerationResult
    {
        public GenerationMode Mode { get; }
        public uint Seed { get; }
        public IReadOnlyList<CourseAttempt> Attempts { get; }
        public DungeonMap? Map { get; }
        public bool Success => Map != null;
        public bool WfcCompleted => Attempts.Any(a => a.Wfc.Success);
        public int RetryCount => Attempts.Count - 1;
        public int ContradictionCount => Attempts.Sum(a => a.Wfc.ContradictionCount);
        public int GlobalRejections => Attempts.Count(a => a.Wfc.Success && !a.Accepted);
        public GlobalValidationResult? Assessment => Success ? Attempts[Attempts.Count - 1].Assessment : null;
        public double ElapsedMilliseconds { get; }
        public string? FailureReason => Success ? null : Attempts[Attempts.Count - 1].RejectionReason;
        internal CourseGenerationResult(GenerationMode mode, uint seed, List<CourseAttempt> attempts, double elapsed)
        {
            Mode = mode; Seed = seed; Attempts = Array.AsReadOnly(attempts.ToArray());
            var last = attempts[attempts.Count - 1]; Map = last.Accepted ? last.Wfc.Map : null; ElapsedMilliseconds = elapsed;
        }
    }

    /// <summary>Identical raw candidates in both course modes. Connected is a separate, stricter gameplay condition.</summary>
    public sealed class CourseGenerator
    {
        private readonly WfcSolver solver;
        private readonly TileSetModel? topologyModel;
        public CourseGenerator(WfcSolver solver, TileSetModel? topologyModel = null)
        {
            this.solver = solver ?? throw new ArgumentNullException(nameof(solver)); this.topologyModel = topologyModel;
            if (topologyModel != null && (!ReferenceEquals(solver.Registry, topologyModel.Registry) || !ReferenceEquals(solver.Rules, topologyModel.Rules)))
                throw new ArgumentException("Topology model must match the solver's registry and rules.");
        }
        public CourseGenerationResult Generate(DungeonSettings settings, GenerationMode mode, int maxAttempts = 50,
            CancellationToken cancellationToken = default, Action<CourseAttempt>? onAttempt = null)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (!Enum.IsDefined(typeof(GenerationMode), mode)) throw new ArgumentException("Unknown generation mode.");
            if (maxAttempts < 1 || maxAttempts > 50) throw new ArgumentOutOfRangeException(nameof(maxAttempts), "Total WFC attempts must be 1..50.");
            bool requiresTopology = mode == GenerationMode.Connected || mode == GenerationMode.RoomConnected;
            if (requiresTopology && (topologyModel == null || !CorridorAnalyzer.CanAnalyze(topologyModel)))
                throw new ArgumentException("Corridor connection checks require a matching TileSetModel with room/corridor module metadata; use the rooms profile.");
            var timer = Stopwatch.StartNew(); var attempts = new List<CourseAttempt>();
            for (int i = 0; i < maxAttempts; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var raw = solver.SolveAttempt(settings, DeterministicRandom.AttemptSeed(settings.Seed, i), cancellationToken);
                GlobalValidationResult? assessment = null; CorridorAnalysisResult? topology = null; double ms = 0;
                if (raw.Success)
                {
                    var assessmentTimer = Stopwatch.StartNew();
                    assessment = GlobalMapValidator.Evaluate(raw.Map!, solver.Rules, settings.Entry, settings.Exit);
                    if (requiresTopology) topology = CorridorAnalyzer.Analyze(raw.Map!, topologyModel!, settings.Entry, cancellationToken);
                    ms = assessmentTimer.Elapsed.TotalMilliseconds;
                }
                // Local measures validity for reporting but never uses it to reject a complete map.
                bool requiresAllReachable = requiresTopology || mode == GenerationMode.FullyConnected;
                bool extraConnectivity = !requiresAllReachable || (assessment != null && assessment.AllWalkableReachable);
                bool usefulCorridors = mode != GenerationMode.Connected || (topology != null && topology.OnlyRoomConnections);
                if (mode == GenerationMode.RoomConnected) usefulCorridors = topology != null && topology.AllCorridorsConnectDifferentRooms;
                bool accepted = raw.Success && (mode == GenerationMode.Local || assessment!.IsValid) && extraConnectivity && usefulCorridors;
                string? extraReason = null;
                if (raw.Success && (mode == GenerationMode.FullyConnected || mode == GenerationMode.RoomConnected) && !accepted)
                {
                    var reasons = assessment!.Failures.ToList();
                    if (!extraConnectivity) reasons.Add($"{mode} requires every room and corridor cell to be reachable; {assessment.WalkableCells - assessment.ReachableCells} walkable cells are disconnected.");
                    if (!usefulCorridors) reasons.Add($"RoomConnected rejects {topology!.NonConnectingCorridorCells} corridor cells that do not lie on a route between different rooms; unattached networks={topology.UnattachedComponents}.");
                    extraReason = string.Join(" ", reasons);
                }
                if (raw.Success && mode == GenerationMode.Connected && !accepted)
                {
                    var reasons = assessment!.Failures.ToList();
                    if (!extraConnectivity) reasons.Add("Game-Connected requires every walkable cell to be reachable.");
                    if (!usefulCorridors) reasons.Add($"Game-Connected rejects corridor topology: deadEnds={topology!.DeadEndCells}, unattached={topology.UnattachedComponents}, cycles={topology.CyclicComponents}, sameRoomReturns={topology.SelfReturningComponents}.");
                    extraReason = string.Join(" ", reasons);
                }
                attempts.Add(new CourseAttempt(raw, assessment, accepted, ms, extraReason, topology));
                onAttempt?.Invoke(attempts[attempts.Count - 1]);
                if (accepted) break;
            }
            return new CourseGenerationResult(mode, settings.Seed, attempts, timer.Elapsed.TotalMilliseconds);
        }
    }
}
