using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace SealedGod.Wfc
{
    public sealed class WaveInitialization
    {
        public WaveGrid Wave { get; }
        public bool Success { get; }
        public int RemovedCandidates { get; }
        public string? FailureReason { get; }
        internal WaveInitialization(WaveGrid wave, bool success, int removed, string? reason = null)
        { Wave = wave; Success = success; RemovedCandidates = removed; FailureReason = reason; }
    }

    public sealed class AttemptResult
    {
        public uint Seed { get; }
        public bool Success => Map != null;
        public DungeonMap? Map { get; }
        public string? FailureReason { get; }
        public int ContradictionCount { get; }
        public int CollapseCount { get; }
        public int RemovedCandidates { get; }
        public double ElapsedMilliseconds { get; }
        internal AttemptResult(uint seed, DungeonMap? map, string? reason, int contradictions, int collapses, int removed, double ms)
        {
            Seed = seed; Map = map; FailureReason = reason; ContradictionCount = contradictions;
            CollapseCount = collapses; RemovedCandidates = removed; ElapsedMilliseconds = ms;
        }
    }

    /// <summary>One local WFC candidate per SolveAttempt. No backtracking, retries, map repair or global validator.</summary>
    public sealed class WfcSolver
    {
        public TileRegistry Registry { get; }
        public AdjacencyRules Rules { get; }
        public WfcSolver(TileRegistry registry, AdjacencyRules rules)
        {
            if (registry == null || rules == null) throw new ArgumentNullException();
            if (!ReferenceEquals(registry, rules.Registry)) throw new ArgumentException("Solver/rules must share the same registry.");
            Registry = registry; Rules = rules;
        }

        public WaveInitialization Initialize(DungeonSettings settings, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            settings.Validate(Registry);
            int entry = Registry.IndexOf(settings.EntryTileId), exit = Registry.IndexOf(settings.ExitTileId);
            int? outside = settings.BoundaryTileId == null ? (int?)null : Registry.IndexOf(settings.BoundaryTileId);
            int[] ordinary = Enumerable.Range(0, Registry.Count).Where(i => Registry[i].Role == TileRole.Ordinary
                && (settings.IncludeHazards || !Registry[i].IsHazard)).ToArray();
            // Special states exist only at their prescribed cells, from the start of the wave.
            var initial = new List<int>(ordinary) { entry, exit };
            // Construct terminal domains separately: restrictions never have to re-add a removed state.
            var wave = new WaveGrid(settings.Width, settings.Height, Registry.Count, initial);
            int removed = 0;
            for (int y = 0; y < settings.Height; y++)
            for (int x = 0; x < settings.Width; x++)
            {
                var point = new GridPoint(x, y);
                var domain = point.Equals(settings.Entry) ? new[] { entry }
                    : point.Equals(settings.Exit) ? new[] { exit } : ordinary;
                removed += wave.Restrict(x, y, domain);
                if (wave[x, y].Count == 0)
                    return new WaveInitialization(wave, false, removed, $"Contradiction: no allowed ordinary state at {point}.");
                int[] boundaryDomain = wave[x, y].Candidates.Where(i =>
                    (y != 0 || BoundaryAllows(i, Direction.North))
                    && (x != settings.Width - 1 || BoundaryAllows(i, Direction.East))
                    && (y != settings.Height - 1 || BoundaryAllows(i, Direction.South))
                    && (x != 0 || BoundaryAllows(i, Direction.West))).ToArray();
                removed += wave.Restrict(x, y, boundaryDomain);
                if (wave[x, y].Count == 0)
                    return new WaveInitialization(wave, false, removed, $"Contradiction: boundary excludes every state at {point}, including any fixed terminal.");
            }
            foreach (var region in settings.Regions)
            {
                var indices = region.AllowedTileIds.Select(Registry.IndexOf).ToArray();
                for (int y = region.Y; y < region.Y + region.Height; y++)
                for (int x = region.X; x < region.X + region.Width; x++)
                {
                    removed += wave.Restrict(x, y, indices);
                    if (wave[x, y].Count == 0)
                        return new WaveInitialization(wave, false, removed, $"Contradiction: preconstraint '{region.Name}' conflicts at ({x},{y}).");
                }
            }
            var propagated = ConstraintPropagator.Propagate(wave, Rules, cancellationToken: cancellationToken);
            return new WaveInitialization(wave, propagated.Success, removed + propagated.RemovedCandidates, propagated.FailureReason);

            bool BoundaryAllows(int tile, Direction direction) => !Registry[tile].IsOpen(direction)
                && (!outside.HasValue || Rules.IsAllowed(tile, outside.Value, direction));
        }

        public AttemptResult SolveAttempt(DungeonSettings settings, uint attemptSeed, CancellationToken cancellationToken = default)
        {
            var timer = Stopwatch.StartNew();
            var initialized = Initialize(settings, cancellationToken);
            int removed = initialized.RemovedCandidates, collapses = 0;
            if (!initialized.Success) return Failure(initialized.FailureReason!);
            var wave = initialized.Wave;
            var random = new DeterministicRandom(attemptSeed);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int selected = SelectMrv(wave, random);
                if (selected < 0) break;
                int x = selected % wave.Width, y = selected / wave.Width;
                int choice = WeightedChoice.Choose(Registry, wave[x, y].Candidates, random);
                removed += wave.Restrict(x, y, new[] { choice });
                collapses++;
                var propagated = ConstraintPropagator.Propagate(wave, Rules, new[] { new GridPoint(x, y) }, cancellationToken);
                removed += propagated.RemovedCandidates;
                if (!propagated.Success) return Failure(propagated.FailureReason!);
            }
            // A successful result is built only after every domain has exactly one state.
            if (Enumerable.Range(0, wave.CellCount).Any(i => wave.At(i).Count != 1))
                return Failure("Contradiction: incomplete final wave.");
            var map = new DungeonMap(wave.Width, wave.Height, Registry,
                Enumerable.Range(0, wave.CellCount).Select(i => wave.At(i).Candidates[0]));
            var finalCheck = LocalMapValidator.Validate(map, Rules, settings);
            if (!finalCheck.IsValid) return Failure("Final local verification failed: " + string.Join("; ", finalCheck.Errors));
            return new AttemptResult(attemptSeed, map, null, 0, collapses, removed, timer.Elapsed.TotalMilliseconds);

            AttemptResult Failure(string reason) => new AttemptResult(attemptSeed, null, reason, 1, collapses, removed, timer.Elapsed.TotalMilliseconds);
        }

        private static int SelectMrv(WaveGrid wave, DeterministicRandom random)
        {
            int min = int.MaxValue, ties = 0, selected = -1;
            for (int i = 0; i < wave.CellCount; i++)
            {
                int count = wave.At(i).Count;
                if (count <= 1) continue;
                if (count < min) { min = count; ties = 1; selected = i; }
                else if (count == min && random.NextInt(++ties) == 0) selected = i;
            }
            return selected;
        }
    }

    public sealed class GenerationResult
    {
        public uint Seed { get; }
        public IReadOnlyList<AttemptResult> Attempts { get; }
        public bool Success => Map != null;
        public DungeonMap? Map { get; }
        public int RetryCount => Math.Max(0, Attempts.Count - 1);
        public int ContradictionCount => Attempts.Sum(a => a.ContradictionCount);
        public double ElapsedMilliseconds { get; }
        public string? FailureReason => Success ? null : Attempts[Attempts.Count - 1].FailureReason;
        internal GenerationResult(uint seed, List<AttemptResult> attempts, double elapsed)
        { Seed = seed; Attempts = Array.AsReadOnly(attempts.ToArray()); Map = attempts[attempts.Count - 1].Map; ElapsedMilliseconds = elapsed; }
    }

    /// <summary>Bounded local retry orchestration. Future global acceptance must wrap single SolveAttempt calls separately.</summary>
    public sealed class DungeonGenerator
    {
        private readonly WfcSolver solver;
        public DungeonGenerator(WfcSolver solver) { this.solver = solver ?? throw new ArgumentNullException(nameof(solver)); }
        public GenerationResult Generate(DungeonSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            var timer = Stopwatch.StartNew();
            var attempts = new List<AttemptResult>();
            for (int attempt = 0; attempt <= settings.MaxRetries; attempt++)
            {
                var result = solver.SolveAttempt(settings, DeterministicRandom.AttemptSeed(settings.Seed, attempt));
                attempts.Add(result);
                if (result.Success) break;
            }
            return new GenerationResult(settings.Seed, attempts, timer.Elapsed.TotalMilliseconds);
        }
    }
}
