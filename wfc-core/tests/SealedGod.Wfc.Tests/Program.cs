using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using SealedGod.Wfc;

// Dependency-free executable test runner: every failed assertion produces a nonzero process exit.
// Run with dotnet run, NOT dotnet test (there is no external test adapter).
internal static class Program
{
    private static readonly TileRegistry Registry = TileSetLoader.LoadProposed();
    private static readonly AdjacencyRules Rules = AdjacencyRules.MatchOpenings(Registry);
    private static readonly WfcSolver Solver = new WfcSolver(Registry, Rules);
    private static readonly List<string> Log = new List<string>();
    private static int seedCount = 256;

    private static int Main(string[] args)
    {
        string? report = null;
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--seeds" && i + 1 < args.Length) seedCount = int.Parse(args[++i], CultureInfo.InvariantCulture);
                else if (args[i] == "--report" && i + 1 < args.Length) report = args[++i];
                else throw new ArgumentException("Options: --seeds COUNT --report PATH");
            }
            if (seedCount < 1 || seedCount > 10000) throw new ArgumentException("Seed count must be 1..10000.");
        }
        catch (Exception error) { Console.Error.WriteLine(error.Message); return 2; }

        var tests = new (string Name, Action Run)[]
        {
            ("completed map has exactly 32x32 singleton states", CompletedMap),
            ("every directional adjacency and exterior edge is legal", AllEdges),
            ("terminal states are unique and pre-collapsed only at configured positions", FixedTerminals),
            ("safe-room preconstraints persist with hazards enabled", SafeRooms),
            ("same seed/configuration reproduces IDs, attempts and counters", Reproducibility),
            ("a set of distinct seeds can generate different layouts", SeedDiversity),
            ("queue propagation removes unsupported states through multiple cells", Propagation),
            ("propagation detects a singleton conflict immediately", DirectContradiction),
            ("weighted selection never escapes a legal candidate subset", WeightedLegality),
            ("weighted sampling respects a deterministic 1:9 distribution", WeightedDistribution),
            ("invalid weights, IDs, openings and roles are rejected", InvalidTiles),
            ("incomplete, unknown and nonreciprocal explicit rules are rejected", InvalidRules),
            ("explicit rules cannot connect mismatched openings", MismatchedOpenings),
            ("matching and explicit tables agree, including CanTraverse", Traversal),
            ("contradictory preconstraints fail without erasing fixed states", ConflictingRegions),
            ("unsafe floor, invalid terminals and out-of-bounds rooms are rejected", InvalidSettings),
            ("unsatisfiable boundary configuration stops at the attempt budget", UnsatisfiableBoundary),
            ("arc-consistent but unsatisfiable input fails after observation, with bounded retries", UnsatisfiableAfterObservation),
            ("a failed attempt can be followed by a reproducible successful retry", SuccessfulRetry),
            ("final local validator rejects an invalid completed map", InvalidMap),
            ("PRNG golden value and attempt seeds are stable including uint wraparound", RandomContract),
            ("JSON configuration validates required data and tile declarations", JsonConfiguration),
            ("many-seed stability records measured outcomes without a success quota", Stability)
        };
        int failed = 0;
        var timer = Stopwatch.StartNew();
        foreach (var test in tests)
        {
            try { test.Run(); Write("PASS " + test.Name); }
            catch (Exception error) { failed++; Write("FAIL " + test.Name + "\n" + error); }
        }
        Write($"Tests={tests.Length}; Passed={tests.Length - failed}; Failed={failed}; ElapsedMs={timer.Elapsed.TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture)}");
        if (report != null) File.WriteAllLines(report, Log, new UTF8Encoding(false));
        return failed == 0 ? 0 : 1;
    }

    private static void Write(string value) { Log.Add(value); Console.WriteLine(value); }
    private static void Check(bool condition, string message = "Assertion failed") { if (!condition) throw new InvalidOperationException(message); }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
    private static GenerationResult Generate(uint seed = 4480, bool hazards = false) =>
        new DungeonGenerator(Solver).Generate(new DungeonSettings(seed: seed, includeHazards: hazards));
    private static string Layout(DungeonMap map) => string.Join(",", Enumerable.Range(0, map.Width * map.Height).Select(i => map[i % map.Width, i / map.Width].Id));
    private static TileDefinition Closed(string id, double weight = 1) => new TileDefinition(id, id, false, weight, Openings.None, '#');

    private static void CompletedMap()
    {
        var result = Generate();
        Check(result.Success && result.Map != null, result.FailureReason ?? "No complete map");
        var map = result.Map!;
        Check(map.Width == 32 && map.Height == 32);
        Check(map.CountTiles().Values.Sum() == 1024);
        Check(map.ToAscii().Split('\n').Length == 32 && map.ToAscii().Split('\n').All(row => row.Length == 32));
        for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++) Check(Registry.IndexOf(map[x, y].Id) == map.GetTileIndex(x, y));
    }

    private static void AllEdges()
    {
        var map = Generate().Map!;
        Check(LocalMapValidator.Validate(map, Rules, new DungeonSettings()).IsValid);
        // Independently inspect all four directions, including outward-facing edges.
        var dx = new[] { 0, 1, 0, -1 }; var dy = new[] { -1, 0, 1, 0 };
        for (int y = 0; y < map.Height; y++) for (int x = 0; x < map.Width; x++)
        for (int d = 0; d < 4; d++)
        {
            int nx = x + dx[d], ny = y + dy[d];
            bool open = (((int)map[x, y].Openings >> d) & 1) == 1;
            if (nx < 0 || nx >= 32 || ny < 0 || ny >= 32) Check(!open, "Outward opening");
            else
            {
                Check(open == ((((int)map[nx, ny].Openings >> ((d + 2) % 4)) & 1) == 1));
                Check(Rules.IsAllowed(map.GetTileIndex(x, y), map.GetTileIndex(nx, ny), (Direction)d));
            }
        }
    }

    private static void FixedTerminals()
    {
        var settings = new DungeonSettings(entry: new GridPoint(6, 5), exit: new GridPoint(25, 26));
        var initial = Solver.Initialize(settings);
        Check(initial.Success, initial.FailureReason ?? "Initialization failed");
        int entry = Registry.IndexOf("entry"), exit = Registry.IndexOf("exit");
        for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++)
        {
            if (x == 6 && y == 5) Check(initial.Wave[x, y].Count == 1 && initial.Wave[x, y].Contains(entry));
            else if (x == 25 && y == 26) Check(initial.Wave[x, y].Count == 1 && initial.Wave[x, y].Contains(exit));
            else Check(!initial.Wave[x, y].Contains(entry) && !initial.Wave[x, y].Contains(exit));
        }
        var map = new DungeonGenerator(Solver).Generate(settings).Map!;
        Check(map[6, 5].Id == "entry" && map[25, 26].Id == "exit");
        Check(map.CountTiles()["entry"] == 1 && map.CountTiles()["exit"] == 1);
    }

    private static void SafeRooms()
    {
        var settings = new DungeonSettings(includeHazards: true);
        var map = new DungeonGenerator(Solver).Generate(settings).Map!;
        foreach (var region in settings.Regions)
        for (int y = region.Y; y < region.Y + region.Height; y++)
        for (int x = region.X; x < region.X + region.Width; x++)
        {
            Check(map[x, y].Walkable && !map[x, y].IsHazard);
            Check(map[x, y].Role != TileRole.Ordinary || map[x, y].Id == "room_floor");
            if (x + 1 < region.X + region.Width) Check(Rules.CanTraverse(map.GetTileIndex(x, y), map.GetTileIndex(x + 1, y), Direction.East));
            if (y + 1 < region.Y + region.Height) Check(Rules.CanTraverse(map.GetTileIndex(x, y), map.GetTileIndex(x, y + 1), Direction.South));
        }
        Check(settings.Regions[0].Width == 5 && settings.Regions[0].Height == 5);
        Check(settings.Regions[1].Width == 3 && settings.Regions[1].Height == 3);
        Check(Generate().Map!.CountTiles()["lava"] == 0 && Generate().Map!.CountTiles()["void"] == 0);
        Check(map.CountTiles()["lava"] > 0 && map.CountTiles()["void"] > 0, "Enabled hazard states should be exercised by this fixture.");
    }

    private static void Reproducibility()
    {
        foreach (uint seed in new[] { 0u, 4480u, uint.MaxValue })
        {
            var a = Generate(seed); var b = Generate(seed);
            Check(a.Success == b.Success && Layout(a.Map!) == Layout(b.Map!));
            Check(a.RetryCount == b.RetryCount && a.ContradictionCount == b.ContradictionCount);
            Check(a.Attempts.Select(t => t.Seed).SequenceEqual(b.Attempts.Select(t => t.Seed)));
            Check(a.Attempts.Select(t => t.CollapseCount).SequenceEqual(b.Attempts.Select(t => t.CollapseCount)));
        }
    }

    private static void SeedDiversity()
    {
        var layouts = new HashSet<string>(StringComparer.Ordinal);
        for (uint seed = 0; seed < 16; seed++) { var generated = Generate(seed); if (generated.Map != null) layouts.Add(Layout(generated.Map)); }
        Check(layouts.Count > 1, "No layout diversity across a set of 16 seeds.");
    }

    private static void Propagation()
    {
        var registry = new TileRegistry(new[] { Closed("wall"), new TileDefinition("h", "horizontal", true, 1, Openings.East | Openings.West, '-') });
        var rules = AdjacencyRules.MatchOpenings(registry);
        var wave = new WaveGrid(4, 1, registry.Count);
        wave.Restrict(0, 0, new[] { 1 });
        var propagated = ConstraintPropagator.Propagate(wave, rules);
        Check(propagated.Success && propagated.RemovedCandidates == 3);
        for (int x = 0; x < 4; x++) Check(wave[x, 0].Count == 1 && wave[x, 0].Contains(1));
        AssertSupported(wave, rules);
        var again = ConstraintPropagator.Propagate(wave, rules);
        Check(again.Success && again.RemovedCandidates == 0, "Propagation must reach a fixed point.");
        // Exercise residual multi-state domains too, rather than only singleton results.
        var initial = Solver.Initialize(new DungeonSettings());
        Check(initial.Success); AssertSupported(initial.Wave, Rules);
    }

    private static void AssertSupported(WaveGrid wave, AdjacencyRules rules)
    {
        for (int y = 0; y < wave.Height; y++) for (int x = 0; x < wave.Width; x++)
        foreach (int a in wave[x, y].Candidates) for (int d = 0; d < 4; d++)
        {
            var direction = (Direction)d;
            int nx = x + direction.Dx(), ny = y + direction.Dy();
            if (nx < 0 || nx >= wave.Width || ny < 0 || ny >= wave.Height) continue;
            Check(wave[nx, ny].Candidates.Any(b => rules.IsAllowed(a, b, direction)), $"Unsupported candidate at ({x},{y}) {direction}");
        }
    }

    private static void DirectContradiction()
    {
        var wave = new WaveGrid(2, 1, Registry.Count);
        wave.Restrict(0, 0, new[] { Registry.IndexOf("corridor_h") });
        wave.Restrict(1, 0, new[] { Registry.IndexOf("wall") });
        var propagated = ConstraintPropagator.Propagate(wave, Rules);
        Check(!propagated.Success && propagated.FailureReason!.Contains("Contradiction"));
        Check(wave[0, 0].Count == 0 || wave[1, 0].Count == 0);
    }

    private static void WeightedLegality()
    {
        var domain = new[] { Registry.IndexOf("corner_ne"), Registry.IndexOf("room_floor") };
        var random = new DeterministicRandom(118);
        for (int i = 0; i < 10000; i++) Check(domain.Contains(WeightedChoice.Choose(Registry, domain, random)));
        for (int i = 0; i < 100; i++) Check(WeightedChoice.Choose(Registry, new[] { domain[0] }, random) == domain[0]);
        Throws<ArgumentException>(() => WeightedChoice.Choose(Registry, Array.Empty<int>(), random));
        Throws<ArgumentException>(() => WeightedChoice.Choose(Registry, new[] { -1 }, random));
        Throws<ArgumentException>(() => WeightedChoice.Choose(Registry, new[] { 1, 1 }, random));
    }

    private static void WeightedDistribution()
    {
        var registry = new TileRegistry(new[] { Closed("low", 1), Closed("high", 9) });
        var random = new DeterministicRandom(90210);
        int high = 0;
        for (int i = 0; i < 10000; i++) if (WeightedChoice.Choose(registry, new[] { 0, 1 }, random) == 1) high++;
        Check(high > 8500 && high < 9500, "Weighted choice ignored weights: " + high);
    }

    private static void InvalidTiles()
    {
        foreach (double weight in new[] { 0, -1, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            Throws<ArgumentException>(() => Closed("bad", weight));
        Throws<ArgumentException>(() => new TileRegistry(new[] { Closed("a", double.MaxValue), Closed("b", double.MaxValue) }));
        Throws<ArgumentException>(() => new TileRegistry(new[] { Closed("a"), Closed("a") }));
        Throws<ArgumentException>(() => new TileDefinition("a", "a", false, 1, Openings.North, '#'));
        Throws<ArgumentException>(() => new TileDefinition("a", "a", true, 1, (Openings)16, '.'));
        Throws<ArgumentException>(() => new TileDefinition("a", "a", true, 1, Openings.None, 'E'));
        Throws<ArgumentException>(() => new TileDefinition("a", "a", false, 1, Openings.None, 'E', TileRole.Entry));
    }

    private static List<AdjacencyRow> RowsOf(AdjacencyRules rules) =>
        (from a in Enumerable.Range(0, rules.Registry.Count)
         from d in Enumerable.Range(0, 4)
         select new AdjacencyRow(rules.Registry[a].Id, (Direction)d, Enumerable.Range(0, rules.Registry.Count)
             .Where(b => rules.IsAllowed(a, b, (Direction)d)).Select(b => rules.Registry[b].Id))).ToList();

    private static void InvalidRules()
    {
        var registry = new TileRegistry(new[] { Closed("a"), Closed("b") });
        var rows = RowsOf(AdjacencyRules.MatchOpenings(registry));
        Throws<ArgumentException>(() => AdjacencyRules.FromExplicit(registry, rows.Skip(1)));
        Throws<ArgumentException>(() => AdjacencyRules.FromExplicit(registry, rows.Concat(new[] { rows[0] })));
        rows[1] = new AdjacencyRow("a", Direction.East, new[] { "a" }); // b West a still allowed.
        Throws<ArgumentException>(() => AdjacencyRules.FromExplicit(registry, rows));
        rows[1] = new AdjacencyRow("a", Direction.East, Array.Empty<string>());
        Throws<ArgumentException>(() => AdjacencyRules.FromExplicit(registry, rows));
        rows[1] = new AdjacencyRow("a", Direction.East, new[] { "missing" });
        Throws<ArgumentException>(() => AdjacencyRules.FromExplicit(registry, rows));
        var unsupported = new TileRegistry(new[] { new TileDefinition("north", "north only", true, 1, Openings.North, 'n') });
        Throws<ArgumentException>(() => AdjacencyRules.MatchOpenings(unsupported));
    }

    private static void MismatchedOpenings()
    {
        var registry = new TileRegistry(new[] { Closed("a"), new TileDefinition("b", "b", true, 1, (Openings)15, '.') });
        var rows = RowsOf(AdjacencyRules.MatchOpenings(registry));
        rows[1] = new AdjacencyRow("a", Direction.East, new[] { "a", "b" });
        rows[7] = new AdjacencyRow("b", Direction.West, new[] { "a", "b" });
        Throws<ArgumentException>(() => AdjacencyRules.FromExplicit(registry, rows));
    }

    private static void Traversal()
    {
        var explicitRules = AdjacencyRules.FromExplicit(Registry, RowsOf(Rules));
        for (int a = 0; a < Registry.Count; a++) for (int b = 0; b < Registry.Count; b++) for (int d = 0; d < 4; d++)
        {
            var direction = (Direction)d;
            Check(Rules.IsAllowed(a, b, direction) == explicitRules.IsAllowed(a, b, direction));
            Check(Rules.IsAllowed(a, b, direction) == Rules.IsAllowed(b, a, direction.Opposite()));
            Check(Rules.CanTraverse(a, b, direction) == Rules.CanTraverse(b, a, direction.Opposite()));
        }
        int wall = Registry.IndexOf("wall"), north = Registry.IndexOf("dead_n");
        Check(Rules.IsAllowed(wall, north, Direction.East) && !Rules.CanTraverse(wall, north, Direction.East));
        int v = Registry.IndexOf("corridor_v");
        Check(Rules.IsAllowed(v, v, Direction.East) && !Rules.CanTraverse(v, v, Direction.East));
        Check(Rules.CanTraverse(v, v, Direction.North));
    }

    private static void ConflictingRegions()
    {
        var conflict = new PreconstraintRegion("deliberate wall conflict", 4, 4, 1, 1, new[] { "wall" });
        var settings = new DungeonSettings(maxRetries: 2, preconstraints: new[] { conflict });
        var result = new DungeonGenerator(Solver).Generate(settings);
        Check(!result.Success && result.Map == null && result.Attempts.Count == 3 && result.ContradictionCount == 3);
        Check(result.FailureReason!.Contains(conflict.Name));
        Check(result.Attempts.All(a => a.CollapseCount == 0 && a.Map == null));
        var adjacentWall = new PreconstraintRegion("wall next to entrance", 3, 4, 1, 1, new[] { "wall" });
        var noRooms = new DungeonSettings(maxRetries: 0, useDefaultSafeRooms: false, preconstraints: new[] { adjacentWall });
        Check(!Solver.SolveAttempt(noRooms, 1).Success);
    }

    private static void InvalidSettings()
    {
        Throws<ArgumentException>(() => new DungeonSettings(width: 0));
        Throws<ArgumentException>(() => new DungeonSettings(entry: new GridPoint(0, 0)));
        Throws<ArgumentException>(() => new DungeonSettings(exit: new GridPoint(4, 4)));
        Throws<ArgumentException>(() => new DungeonSettings(maxRetries: -1));
        Throws<ArgumentException>(() => new DungeonSettings(preconstraints: new[] { new PreconstraintRegion("outside", 31, 31, 2, 2, new[] { "wall" }) }));
        Throws<ArgumentException>(() => Solver.Initialize(new DungeonSettings(floorTileId: "lava")));
        Throws<ArgumentException>(() => Solver.Initialize(new DungeonSettings(floorTileId: "dead_n")));
        Throws<ArgumentException>(() => new DungeonSettings(entrySafeRadius: 1));
        Throws<ArgumentException>(() => new DungeonSettings(exitSafeRadius: 0));
        Throws<ArgumentException>(() => Solver.Initialize(new DungeonSettings(entryTileId: "wall")));
        var registry = new TileRegistry(Registry.Tiles.Where(t => t.Role != TileRole.Exit));
        Throws<ArgumentException>(() => new WfcSolver(registry, AdjacencyRules.MatchOpenings(registry)).Initialize(new DungeonSettings()));
    }

    private static void UnsatisfiableBoundary()
    {
        var settings = new DungeonSettings(maxRetries: 3, entry: new GridPoint(0, 0), useDefaultSafeRooms: false);
        var result = new DungeonGenerator(Solver).Generate(settings);
        Check(!result.Success && result.Map == null && result.RetryCount == 3 && result.Attempts.Count == 4);
        Check(result.ContradictionCount == 4 && result.Attempts.All(a => a.CollapseCount == 0));
        Check(result.FailureReason!.Contains("boundary"));
    }

    // Synthetic CSP: horizontal cycle (0 1 2), vertical swap (0 1). Their commutator has no
    // fixed point on 0..2, so any 2x2 ordinary block is impossible despite initial arc consistency.
    // Optional color 3 is fixed in both directions and permits successful retries.
    private static WfcSolver PermutationSolver(bool includeFixedColor)
    {
        int colors = includeFixedColor ? 4 : 3;
        var definitions = new List<TileDefinition>();
        for (int i = 0; i < colors; i++) definitions.Add(new TileDefinition("c" + i, "color" + i, false, 1, Openings.None, (char)('0' + i)));
        definitions.Add(new TileDefinition("entry", "entry", true, 1, Openings.None, 'E', TileRole.Entry));
        definitions.Add(new TileDefinition("exit", "exit", true, 1, Openings.None, 'X', TileRole.Exit));
        var registry = new TileRegistry(definitions);
        var rows = new List<AdjacencyRow>();
        for (int a = 0; a < registry.Count; a++) for (int d = 0; d < 4; d++)
        {
            if (a >= colors) { rows.Add(new AdjacencyRow(registry[a].Id, (Direction)d, registry.Tiles.Select(t => t.Id))); continue; }
            int target = a;
            if (a < 3)
            {
                if (d == 1) target = (a + 1) % 3;
                else if (d == 3) target = (a + 2) % 3;
                else target = a == 0 ? 1 : a == 1 ? 0 : 2;
            }
            rows.Add(new AdjacencyRow(registry[a].Id, (Direction)d, new[] { registry[target].Id, "entry", "exit" }));
        }
        return new WfcSolver(registry, AdjacencyRules.FromExplicit(registry, rows));
    }

    private static DungeonSettings PermutationSettings(uint seed, int retries) => new DungeonSettings(4, 4, seed, retries,
        new GridPoint(0, 0), new GridPoint(3, 3), useDefaultSafeRooms: false);

    private static void UnsatisfiableAfterObservation()
    {
        var solver = PermutationSolver(false);
        var settings = PermutationSettings(10, 3);
        var initial = solver.Initialize(settings);
        Check(initial.Success); AssertSupported(initial.Wave, solver.Rules);
        var result = new DungeonGenerator(solver).Generate(settings);
        Check(!result.Success && result.Map == null && result.Attempts.Count == 4 && result.ContradictionCount == 4);
        Check(result.Attempts.All(a => a.CollapseCount > 0 && a.CollapseCount <= 14 && a.Map == null));
        Check(result.Attempts.Select(a => a.Seed).Distinct().Count() == 4);
    }

    private static void SuccessfulRetry()
    {
        var solver = PermutationSolver(true);
        for (uint seed = 0; seed < 32; seed++)
        {
            var settings = PermutationSettings(seed, 8);
            var result = new DungeonGenerator(solver).Generate(settings);
            if (!result.Success || result.RetryCount == 0) continue;
            var repeated = new DungeonGenerator(solver).Generate(settings);
            Check(Layout(result.Map!) == Layout(repeated.Map!));
            Check(result.Attempts.Select(a => a.Seed).SequenceEqual(repeated.Attempts.Select(a => a.Seed)));
            Check(result.ContradictionCount == result.RetryCount);
            Check(result.Attempts.Take(result.RetryCount).All(a => !a.Success && a.Map == null));
            Check(LocalMapValidator.Validate(result.Map!, solver.Rules, settings).IsValid);
            return;
        }
        throw new InvalidOperationException("No retry-success fixture found among the fixed test seeds.");
    }

    private static void InvalidMap()
    {
        var indices = Enumerable.Repeat(Registry.IndexOf("wall"), 1024).ToArray();
        indices[4 * 32 + 4] = Registry.IndexOf("entry"); indices[27 * 32 + 27] = Registry.IndexOf("exit");
        var result = LocalMapValidator.Validate(new DungeonMap(32, 32, Registry, indices), Rules, new DungeonSettings());
        Check(!result.IsValid && result.Errors.Any(e => e.Contains("Illegal adjacency")));
        indices[0] = Registry.IndexOf("room_floor");
        Check(LocalMapValidator.Validate(new DungeonMap(32, 32, Registry, indices), Rules).Errors.Any(e => e.Contains("Outward opening")));
        Throws<ArgumentException>(() => new DungeonMap(32, 32, Registry, indices.Take(1023)));
    }

    private static void RandomContract()
    {
        Check(new DeterministicRandom(0).NextUInt64() == 0xE220A8397B1DCDAFUL);
        foreach (uint seed in new[] { 0u, uint.MaxValue })
        {
            var sequence = Enumerable.Range(0, 10001).Select(i => DeterministicRandom.AttemptSeed(seed, i)).ToArray();
            Check(sequence[0] == seed && sequence.Distinct().Count() == sequence.Length);
            Check(sequence[1] == unchecked(seed + 0x9E3779B9u));
        }
        Throws<ArgumentOutOfRangeException>(() => new DeterministicRandom(0).NextInt(0));
    }

    private static void JsonConfiguration()
    {
        Check(Registry.Count == 21 && Registry.Tiles.All(t => t.Weight > 0));
        var masks = Registry.Tiles.Where(t => t.Role == TileRole.Ordinary && !t.IsHazard).Select(t => (int)t.Openings).Distinct();
        Check(masks.Count() == 16, "Proposed ordinary tiles should cover all sixteen opening masks.");
        var text = "{\"status\":\"proposed\",\"matching\":\"openings\",\"tiles\":[{\"id\":\"a\"}]}";
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(text))) Throws<SerializationException>(() => TileSetLoader.Load(stream));
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("{\"status\":\"final\",\"matching\":\"openings\",\"tiles\":[]}")))
            Throws<ArgumentException>(() => TileSetLoader.Load(stream));
    }

    private static void Stability()
    {
        // Reproducible pseudorandom seed corpus. No expected success percentage is asserted.
        var seedRandom = new DeterministicRandom(0x4480);
        var corpus = new List<uint>();
        var seen = new HashSet<uint>();
        while (corpus.Count < seedCount)
        {
            uint seed = (uint)(seedRandom.NextUInt64() >> 32);
            if (seen.Add(seed)) corpus.Add(seed);
        }
        Write("STABILITY seed corpus: SplitMix64 seed=17536 (0x4480), upper 32 bits, unique draws; [" + string.Join(", ", corpus) + "]");
        int successes = 0, failures = 0, contradictions = 0, minCollapses = int.MaxValue, maxCollapses = 0;
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < seedCount; i++)
        {
            var settings = new DungeonSettings(seed: corpus[i], maxRetries: 0);
            var result = new DungeonGenerator(Solver).Generate(settings);
            Check(result.Attempts.Count == 1);
            contradictions += result.ContradictionCount;
            if (result.Success)
            {
                successes++; Check(result.Map != null && LocalMapValidator.Validate(result.Map, Rules, settings).IsValid, "Illegal map at seed " + corpus[i]);
                minCollapses = Math.Min(minCollapses, result.Attempts[0].CollapseCount); maxCollapses = Math.Max(maxCollapses, result.Attempts[0].CollapseCount);
            }
            else { failures++; Check(result.Map == null && !string.IsNullOrEmpty(result.FailureReason)); Write($"STABILITY failure seed={corpus[i]}: {result.FailureReason}"); }
        }
        Write($"STABILITY default, pseudorandom seeds={seedCount}, retries=0: Successes={successes}; Failures={failures}; SuccessRate={(100.0 * successes / seedCount).ToString("F2", CultureInfo.InvariantCulture)}%; Contradictions={contradictions}; CollapseRange={(successes == 0 ? "N/A" : minCollapses + ".." + maxCollapses)}; ElapsedMs={timer.Elapsed.TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture)}");
        int hazardSeeds = Math.Min(seedCount, 64), hazardSuccess = 0, hazardContradictions = 0;
        for (uint i = 0; i < hazardSeeds; i++)
        {
            var settings = new DungeonSettings(seed: i, maxRetries: 0, includeHazards: true);
            var result = new DungeonGenerator(Solver).Generate(settings);
            hazardContradictions += result.ContradictionCount;
            if (result.Success) { hazardSuccess++; Check(LocalMapValidator.Validate(result.Map!, Rules, settings).IsValid); }
            else Check(result.Map == null && !string.IsNullOrEmpty(result.FailureReason));
        }
        Write($"STABILITY hazards, seeds=0..{hazardSeeds - 1}, retries=0: Successes={hazardSuccess}; Failures={hazardSeeds - hazardSuccess}; SuccessRate={(100.0 * hazardSuccess / hazardSeeds).ToString("F2", CultureInfo.InvariantCulture)}%; Contradictions={hazardContradictions}");
    }
}
