using System.Globalization;
using SealedGod.Wfc.Generation;

namespace SealedGod.Viewer;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            if (args.Length > 0) return Export(args);
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
            return 0;
        }
        catch (Exception error)
        {
            if (args.Length == 0) MessageBox.Show(error.Message, "WFC Viewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else Console.Error.WriteLine(error);
            return 2;
        }
    }

    private static int Export(string[] args)
    {
        string? directory = null; uint seed = 4480; int attempts = 50;
        bool hazards = false, grid = false, path = false, rooms = false;
        GenerationMode mode = GenerationMode.RoomConnected;
        for (int i = 0; i < args.Length; i++)
        {
            string Value() => ++i < args.Length ? args[i] : throw new ArgumentException("Missing option value.");
            switch (args[i])
            {
                case "--export": directory = Value(); break;
                case "--seed": seed = uint.Parse(Value(), CultureInfo.InvariantCulture); break;
                case "--attempts": attempts = int.Parse(Value(), CultureInfo.InvariantCulture); break;
                case "--hazards": hazards = true; break;
                case "--grid": grid = true; break;
                case "--path": path = true; break;
                case "--rooms": rooms = true; break;
                case "--mode": mode = Value() switch { "local" => GenerationMode.Local, "validated" => GenerationMode.Validated,
                    "rooms" => GenerationMode.RoomConnected, "full" => GenerationMode.FullyConnected,
                    _ => throw new ArgumentException("Mode must be rooms, full, local or validated.") }; break;
                default: throw new ArgumentException("Options: --export NEW_DIRECTORY [--seed UINT] [--mode rooms|full|local|validated] [--attempts 1..50] [--hazards] [--grid] [--path] [--rooms]");
            }
        }
        if (directory == null) throw new ArgumentException("Provide --export NEW_DIRECTORY.");
        directory = System.IO.Path.GetFullPath(directory);
        if (File.Exists(directory) || (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any()))
            throw new IOException("Export destination must be a new or empty directory; existing results are not overwritten.");
        var session = MapSession.Generate(seed, mode, hazards, attempts);
        Directory.CreateDirectory(directory);
        session.SaveJson(System.IO.Path.Combine(directory, "map.json"), grid, path, rooms);
        session.SaveRules(System.IO.Path.Combine(directory, "adjacency.json"));
        File.Copy(MapSession.ConfigPath, System.IO.Path.Combine(directory, System.IO.Path.GetFileName(MapSession.ConfigPath)));
        if (session.Result.Success)
        {
            using var renderer = new MapRenderer();
            renderer.SavePoster(session, System.IO.Path.Combine(directory, "map.png"), grid, path, rooms);
        }
        Console.WriteLine($"{directory} | success={session.Result.Success} | attempts={session.Result.Attempts.Count}");
        return session.Result.Success ? 0 : 1;
    }
}
