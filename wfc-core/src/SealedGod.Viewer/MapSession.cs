using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SealedGod.Wfc;
using SealedGod.Wfc.Analysis;
using SealedGod.Wfc.Generation;

namespace SealedGod.Viewer;

// UI and exports consume the same immutable result. Neither can edit a logical cell.
internal sealed class MapSession
{
    public const string Profile = "milestone2-v3";
    public TileSetModel Model { get; }
    public DungeonSettings Settings { get; }
    public CourseGenerationResult Result { get; }
    public IReadOnlyList<DetectedRoom> Rooms { get; }
    public CorridorAnalysisResult? Corridors { get; }
    public IReadOnlyList<GridPoint> Path { get; }
    public string ConfigHash { get; }
    public string SpriteHash { get; }
    public string? MapHash { get; }
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public static string ConfigPath => System.IO.Path.Combine(AppContext.BaseDirectory, "config", "tiles.milestone2.v3.json");
    public static string SpritePath => System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "4480_SpriteSheet.png");

    private MapSession(TileSetModel model, DungeonSettings settings, CourseGenerationResult result, byte[] config)
    {
        Model = model; Settings = settings; Result = result;
        ConfigHash = Convert.ToHexString(SHA256.HashData(config));
        SpriteHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(SpritePath)));
        Rooms = result.Map == null ? Array.Empty<DetectedRoom>() : RoomAnalyzer.Find(result.Map, model);
        Corridors = result.Map == null ? null : CorridorAnalyzer.Analyze(result.Map, model, settings.Entry);
        Path = FindPath();
        MapHash = result.Map == null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join("\n", Enumerable.Range(0, settings.Height).Select(y =>
                string.Join(",", Enumerable.Range(0, settings.Width).Select(x => result.Map[x, y].Id)))))));
    }

    public static MapSession Generate(uint seed, GenerationMode mode, bool hazards, int attempts,
        CancellationToken token = default, Action<CourseAttempt>? onAttempt = null)
    {
        byte[] config = File.ReadAllBytes(ConfigPath);
        using var stream = new MemoryStream(config);
        var model = TileSetLoader.LoadModel(stream);
        var settings = new DungeonSettings(seed: seed, includeHazards: hazards, boundaryTileId: model.BoundaryTileId);
        var solver = new WfcSolver(model.Registry, model.Rules);
        var result = new CourseGenerator(solver, model).Generate(settings, mode, attempts, token, onAttempt);
        return new MapSession(model, settings, result, config);
    }

    private IReadOnlyList<GridPoint> FindPath()
    {
        var map = Result.Map;
        if (map == null) return Array.Empty<GridPoint>();
        int w = map.Width, start = Settings.Entry.Y * w + Settings.Entry.X, end = Settings.Exit.Y * w + Settings.Exit.X;
        var previous = Enumerable.Repeat(-1, w * map.Height).ToArray();
        var queue = new Queue<int>(); previous[start] = start; queue.Enqueue(start);
        while (queue.Count > 0 && previous[end] < 0)
        {
            int at = queue.Dequeue(), x = at % w, y = at / w;
            foreach (Direction direction in Enum.GetValues<Direction>())
            {
                int nx = x + direction.Dx(), ny = y + direction.Dy(), next = ny * w + nx;
                if (nx < 0 || nx >= w || ny < 0 || ny >= map.Height || previous[next] >= 0) continue;
                if (!Model.Rules.CanTraverse(map.GetTileIndex(x, y), map.GetTileIndex(nx, ny), direction)) continue;
                previous[next] = at; queue.Enqueue(next);
            }
        }
        if (previous[end] < 0) return Array.Empty<GridPoint>();
        var path = new List<GridPoint>();
        for (int at = end; ; at = previous[at]) { path.Add(new GridPoint(at % w, at / w)); if (at == start) break; }
        path.Reverse(); return path.AsReadOnly();
    }

    public object Document(bool grid = false, bool path = false, bool rooms = false)
    {
        var map = Result.Map;
        return new
        {
            schema = "sealed-god-map-v1", profile = Profile, success = Result.Success,
            rendering = new { version = "wood-corridors-v3", grid, path, rooms,
                spriteMappingSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "sprite-map.json")))) },
            mode = Result.Mode.ToString(), seed = Settings.Seed, width = Settings.Width, height = Settings.Height,
            acceptancePolicy = Result.Mode == GenerationMode.RoomConnected ? "all-reachable-and-every-corridor-cell-on-route-between-distinct-rooms-and-course-criteria"
                : Result.Mode == GenerationMode.FullyConnected ? "all-walkable-cells-reachable-and-course-criteria"
                : Result.Mode == GenerationMode.Local ? "local-adjacency-only" : "course-70-percent-and-30-steps",
            hazards = Settings.IncludeHazards, entry = Point(Settings.Entry), exit = Point(Settings.Exit),
            safeAreas = Settings.Regions.Select(r => new { r.Name, r.X, r.Y, r.Width, r.Height, r.AllowedTileIds }),
            configSha256 = ConfigHash, spriteSha256 = SpriteHash, mapSha256 = MapHash,
            matching = Model.Matching, boundaryTileId = Model.BoundaryTileId,
            socketPairs = Model.SocketMates.Where(p => string.CompareOrdinal(p.Key, p.Value) < 0).Select(p => new { a = p.Key, b = p.Value }),
            tiles = Enumerable.Range(0, Model.Registry.Count).Select(TileDocument),
            grid = map == null ? null : Enumerable.Range(0, map.Height).Select(y => Enumerable.Range(0, map.Width).Select(x => map[x, y].Id)),
            rooms = Rooms.Select(r => new { x = r.X, y = r.Y, width = r.Width, height = r.Height, cells = r.Cells, rectangle = r.IsRectangle }),
            path = Path.Select(Point), localValid = map != null,
            validation = Result.Assessment == null ? null : new { globalValid = Result.Assessment.IsValid,
                shortestPath = Result.Assessment.ShortestPath, walkableCells = Result.Assessment.WalkableCells,
                reachableCells = Result.Assessment.ReachableCells, reachableFraction = Result.Assessment.ReachableFraction,
                allWalkableReachable = Result.Assessment.AllWalkableReachable,
                corridorCells = Corridors!.CorridorCells, unreachableCorridorCells = Corridors.UnreachableCorridorCells,
                corridorNetworksWithoutRooms = Corridors.Networks.Count(n => n.RoomIds.Count == 0),
                nonConnectingCorridorCells = Corridors.NonConnectingCorridorCells,
                allCorridorsConnectDifferentRooms = Corridors.AllCorridorsConnectDifferentRooms,
                corridorNetworks = Corridors.Networks.Select(n => new { n.Cells, n.DoorContacts, n.RoomIds }) },
            failureReason = Result.FailureReason, elapsedMilliseconds = Result.ElapsedMilliseconds,
            attempts = Result.Attempts.Select((a, i) => new { index = i + 1, seed = a.Wfc.Seed, completed = a.Wfc.Success,
                accepted = a.Accepted, contradictions = a.Wfc.ContradictionCount, collapses = a.Wfc.CollapseCount,
                removedCandidates = a.Wfc.RemovedCandidates, elapsedMilliseconds = a.Wfc.ElapsedMilliseconds,
                reason = a.RejectionReason, reachableCells = a.Assessment?.ReachableCells,
                walkableCells = a.Assessment?.WalkableCells, nonConnectingCorridorCells = a.CorridorAssessment?.NonConnectingCorridorCells }), logicalCellsEditedAfterWfc = 0
        };
    }

    private static object Point(GridPoint p) => new { x = p.X, y = p.Y };
    private object TileDocument(int i)
    {
        var t = Model.Registry[i];
        return new { id = t.Id, name = t.Name, weight = t.Weight, walkable = t.Walkable, hazard = t.IsHazard,
            role = t.Role.ToString(), visual = t.VisualCategory, module = Model.Module(i),
            openings = string.Concat(Enum.GetValues<Direction>().Where(t.IsOpen).Select(d => "NESW"[(int)d])),
            sockets = Enum.GetValues<Direction>().Select(d => Model.Socket(i, d)) };
    }

    public void SaveJson(string path, bool grid = false, bool showPath = false, bool rooms = false) => File.WriteAllText(path, JsonSerializer.Serialize(Document(grid, showPath, rooms), JsonOptions), new UTF8Encoding(false));

    public void SaveRules(string path)
    {
        var doc = new { profile = Profile, configSha256 = ConfigHash, tiles = Enumerable.Range(0, Model.Registry.Count).Select(TileDocument),
            adjacency = Enumerable.Range(0, Model.Registry.Count).Select(i => new { tile = Model.Registry[i].Id,
                allowed = Enum.GetValues<Direction>().ToDictionary(d => d.ToString(), d => Enumerable.Range(0, Model.Registry.Count)
                    .Where(j => Model.Rules.IsAllowed(i, j, d)).Select(j => Model.Registry[j].Id).ToArray()) }) };
        File.WriteAllText(path, JsonSerializer.Serialize(doc, JsonOptions), new UTF8Encoding(false));
    }
}
