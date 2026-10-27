using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SealedGod.Wfc;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Contains("--help"))
            {
                Console.WriteLine("Simple Tiled WFC - Tower of the Sealed God (proposed tile set)");
                Console.WriteLine("--seed UINT32 --retries N --hazards --tiles PATH --width N --height N");
                Console.WriteLine("--entry X,Y --exit X,Y --entry-radius N --exit-radius N --no-safe-rooms");
                Console.WriteLine("Defaults: 32x32, seed=4480, retries=8, entry=4,4, exit=27,27, radii=2/1.");
                return 0;
            }
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var flags = new HashSet<string>(StringComparer.Ordinal);
            var valueOptions = new HashSet<string>(new[] { "--seed", "--retries", "--tiles", "--width", "--height", "--entry", "--exit", "--entry-radius", "--exit-radius" });
            foreach (string flag in new[] { "--hazards", "--no-safe-rooms" }) flags.Add(flag);
            for (int i = 0; i < args.Length; i++)
            {
                string option = args[i];
                if (!valueOptions.Contains(option) && !flags.Contains(option)) throw new ArgumentException($"Unknown option '{option}'. Use --help.");
                if (values.ContainsKey(option)) throw new ArgumentException($"Repeated option '{option}'.");
                if (flags.Contains(option)) values.Add(option, "true");
                else
                {
                    if (++i >= args.Length) throw new ArgumentException($"Missing value for '{option}'.");
                    values.Add(option, args[i]);
                }
            }
            int IntOption(string option, int fallback) => values.TryGetValue(option, out string? value) ? int.Parse(value, CultureInfo.InvariantCulture) : fallback;
            GridPoint PointOption(string option, GridPoint fallback)
            {
                if (!values.TryGetValue(option, out string? value)) return fallback;
                var parts = value.Split(',');
                if (parts.Length != 2) throw new ArgumentException($"Expected X,Y for '{option}'.");
                return new GridPoint(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
            }
            uint seed = values.TryGetValue("--seed", out string? seedText) ? uint.Parse(seedText, CultureInfo.InvariantCulture) : 4480u;
            TileRegistry registry;
            string configName;
            if (values.TryGetValue("--tiles", out string? path))
            {
                configName = Path.GetFullPath(path);
                using (var stream = File.OpenRead(path)) registry = TileSetLoader.Load(stream);
            }
            else { configName = "embedded config/tiles.proposed.json"; registry = TileSetLoader.LoadProposed(); }
            var rules = AdjacencyRules.MatchOpenings(registry);
            var settings = new DungeonSettings(IntOption("--width", 32), IntOption("--height", 32), seed, IntOption("--retries", 8),
                PointOption("--entry", new GridPoint(4, 4)), PointOption("--exit", new GridPoint(27, 27)),
                values.ContainsKey("--hazards"), !values.ContainsKey("--no-safe-rooms"),
                entrySafeRadius: IntOption("--entry-radius", 2), exitSafeRadius: IntOption("--exit-radius", 1));
            var generated = new DungeonGenerator(new WfcSolver(registry, rules)).Generate(settings);
            Console.WriteLine("Tower of the Sealed God | Simple Tiled WFC | TileSet=proposed");
            Console.WriteLine($"Configuration: {configName}");
            Console.WriteLine($"Size={settings.Width}x{settings.Height}; Entry={settings.Entry}; Exit={settings.Exit}; Hazards={settings.IncludeHazards}");
            Console.WriteLine($"SafeRooms={settings.UsesDefaultSafeRooms}; EntryRadius={settings.EntrySafeRadius}; ExitRadius={settings.ExitSafeRadius}");
            Console.WriteLine($"Seed={generated.Seed}; MaxRetries={settings.MaxRetries}; AttemptSeeds=[{string.Join(", ", generated.Attempts.Select(a => a.Seed))}]");
            Console.WriteLine($"{(generated.Success ? "Success" : "Failure")}; Attempts={generated.Attempts.Count}; Retries={generated.RetryCount}; Contradictions={generated.ContradictionCount}; ElapsedMs={generated.ElapsedMilliseconds.ToString("F3", CultureInfo.InvariantCulture)}");
            foreach (var attempt in generated.Attempts)
            {
                Console.WriteLine($"Attempt seed={attempt.Seed}: {(attempt.Success ? "Success" : "Failure")}; Collapses={attempt.CollapseCount}; RemovedCandidates={attempt.RemovedCandidates}; ElapsedMs={attempt.ElapsedMilliseconds.ToString("F3", CultureInfo.InvariantCulture)}");
                if (attempt.FailureReason != null) Console.WriteLine("  Reason: " + attempt.FailureReason);
            }
            if (generated.Map == null)
            {
                Console.WriteLine("FinalAdjacencyCheck=NOT_RUN (no completed map); StateCounts=NOT_AVAILABLE");
                Console.WriteLine("Reason: " + generated.FailureReason);
                return 1;
            }
            Console.WriteLine("--- MAP (x right, y down, zero-based) ---");
            Console.WriteLine(generated.Map.ToAscii());
            Console.WriteLine("--- END MAP ---");
            var validation = LocalMapValidator.Validate(generated.Map, rules, settings);
            Console.WriteLine("FinalAdjacencyCheck=" + (validation.IsValid ? "PASS" : "FAIL"));
            foreach (string error in validation.Errors) Console.WriteLine(error);
            Console.WriteLine("State counts and legend (all configured states):");
            var counts = generated.Map.CountTiles();
            foreach (var tile in registry.Tiles)
                Console.WriteLine($"  {tile.Id,-14} '{tile.Symbol}': {counts[tile.Id],4}; openings={tile.Openings}; weight={tile.Weight.ToString(CultureInfo.InvariantCulture)}");
            return validation.IsValid ? 0 : 1;
        }
        catch (Exception error) when (error is ArgumentException || error is IOException || error is FormatException
            || error is OverflowException || error is System.Runtime.Serialization.SerializationException)
        {
            Console.Error.WriteLine("Configuration error: " + error.Message);
            return 2;
        }
    }
}
