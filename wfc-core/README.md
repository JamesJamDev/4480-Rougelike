# Dungeon Generator

On Windows with the .NET 8 SDK, double-click `Start-Dungeon.cmd`.
The first map uses seed `4480`.

- Enter a seed and click **Generate**, or click **Random** for a new seed.
- To add lava and void, open **Advanced**, check **Lava and void**, and generate again.
- Click **Save PNG** for the map image or **Save JSON** for the tile data.

Keep **Room connected** selected to require all rooms to be reachable. If no map is found, try another seed.

## Use the WFC core in Unity

Download both files from GitHub using **Download raw file**. Put them in your Unity project as shown below.

| File | Unity project path |
| --- | --- |
| [`SealedGod.Wfc.dll`](unity/SealedGod.Wfc.dll) | `Assets/Plugins/SealedGod.Wfc.dll` |
| [`WfcDungeonGenerator.cs`](unity/WfcDungeonGenerator.cs) | `Assets/Scripts/Wfc/WfcDungeonGenerator.cs` |

Replace any older copy of the DLL. If your level loader uses an `.asmdef`, put
the script in the same assembly. If that assembly uses **Override References**,
add the DLL to its precompiled assembly references. The DLL targets .NET Standard
2.1 and includes the default tile rules. Tested with Unity 6.6 (`6000.6.8f1`).

Add `using SealedGod.Wfc.Integration;` to your level loader. Keep a generator
instance for the loader and call it from an `async` method on Unity's main thread.

```csharp
var generator = new WfcDungeonGenerator();
var settings = generator.CreateSettings(seed: 4480, includeHazards: false);
var result = await generator.GenerateAsync(settings);
var map = result.Map;
if (map == null)
{
    UnityEngine.Debug.LogWarning(result.FailureReason);
    return;
}
```

`GenerateAsync` runs `RoomConnected` generation in the background. Build your
Tilemap from `map` after the `await`, and use `settings.Entry` and `settings.Exit`
to place the player and exit. The tile-reading examples below use `model`,
which you can get from `generator.Model` in Unity. To stop generation on unload,
pass the level's cancellation token and handle `OperationCanceledException`.

## Use the core API directly

For a standalone .NET project, reference
[`SealedGod.Wfc.csproj`](src/SealedGod.Wfc/SealedGod.Wfc.csproj).
To rebuild the DLL after changing the core, run this from `wfc-core/`:

```powershell
dotnet build .\src\SealedGod.Wfc\SealedGod.Wfc.csproj -c Release
```

The rebuilt DLL is in `src/SealedGod.Wfc/bin/Release/netstandard2.1/`.

### Generate a map

```csharp
using System;
using SealedGod.Wfc;
using SealedGod.Wfc.Analysis;
using SealedGod.Wfc.Generation;

var model = TileSetLoader.LoadRoomConnections();
var solver = new WfcSolver(model.Registry, model.Rules);
var generator = new CourseGenerator(solver, model);
var settings = new DungeonSettings(
    seed: 4480,
    includeHazards: true,
    boundaryTileId: model.BoundaryTileId);

var result = generator.Generate(settings, GenerationMode.RoomConnected, maxAttempts: 50);
if (result.Map is not DungeonMap map)
{
    Console.WriteLine(result.FailureReason);
    return;
}

var assessment = result.Assessment!;
Console.WriteLine($"{map.Width} × {map.Height}");
Console.WriteLine($"Reachable: {assessment.ReachableCells}/{assessment.WalkableCells}");
Console.WriteLine($"Entrance to exit: {assessment.ShortestPath} steps");
```

The default grid is 32 × 32, with an entrance at `(4, 4)` and an exit at `(27, 27)`.
Use `settings.Entry` and `settings.Exit` for spawn and exit placement. If you change
the dimensions, ensure both terminals and their safe areas fit inside the grid.
The same seed, rules, settings, mode, and attempt limit reproduce the same result.

`RoomConnected` requires every walkable tile to be reachable from the entrance,
an entrance-to-exit shortest path of at least 30 steps, and every corridor cell
to lie on a route between two different rooms. If the attempt limit is reached,
`Map` is null. Use `result.Attempts` and each attempt's `RejectionReason` to
diagnose failures. For an interactive game, run generation off the main thread
and pass a cancellation token. Apply the result to the scene on the main thread.

### Read tiles, check movement, and find rooms

Continue after a successful generation. Coordinates are zero-based and use
`map[x, y]`, with `x` increasing east and `y` increasing south.

```csharp
(string Id, string Module, string? Visual, Openings Edges) ReadTile(int x, int y)
{
    var tile = map[x, y];
    return (tile.Id, model.Module(map.GetTileIndex(x, y)), tile.VisualCategory, tile.Openings);
}

bool CanStep(GridPoint from, Direction direction)
{
    var to = new GridPoint(from.X + direction.Dx(), from.Y + direction.Dy());
    return settings.Contains(from) && settings.Contains(to) &&
        model.Rules.CanTraverse(
            map.GetTileIndex(from.X, from.Y),
            map.GetTileIndex(to.X, to.Y),
            direction);
}

var entranceTile = ReadTile(settings.Entry.X, settings.Entry.Y);
Console.WriteLine($"Entrance tile: {entranceTile.Id}");

var rooms = RoomAnalyzer.Find(map, model);
foreach (Direction direction in Enum.GetValues(typeof(Direction)))
{
    if (CanStep(settings.Entry, direction))
        Console.WriteLine($"Entrance opens {direction}");
}
Console.WriteLine($"Rooms: {rooms.Count}");
```

Call `ReadTile(x, y)` for each grid cell in your renderer. Use the `corridor`
module for wooden corridors and `Edges` to orient the corridor sprite. For a
Unity Tilemap where positive Y points up, convert a grid point to
`new Vector3Int(x, -y, 0)` and use that conversion for objects as well.

`Walkable` tells you whether a cell can be occupied.
Use `CanTraverse` for a move because both tiles must
permit crossing their shared edge. Lava and void are impassable. A room
footprint can include hazard cells, so use `room.Contains(x, y)`,
`tile.Walkable`, and `tile.Role == TileRole.Ordinary` when selecting a room
tile for an enemy or item.

### Key functions and source files

| Function | Source | When to use it |
| --- | --- | --- |
| `TileSetLoader.LoadRoomConnections()` and `LoadModel(stream)` | [`TileSetLoader.cs`](src/SealedGod.Wfc/TileSetLoader.cs) | Load the embedded rules or test an edited rule file. Use the same model for generation, rendering, and movement. |
| `CourseGenerator.Generate()` | [`CourseGenerator.cs`](src/SealedGod.Wfc/CourseGenerator.cs) | Generate a playable map with `RoomConnected`. Check `result.Map` before building the scene. |
| `DungeonMap[x, y]`, `GetTileIndex()`, and `TileSetModel.Module()` | [`DungeonMap.cs`](src/SealedGod.Wfc/DungeonMap.cs), [`TileSetModel.cs`](src/SealedGod.Wfc/TileSetModel.cs) | Read the cell, look up its module, and pick the sprite. Tile properties are in [`Tiles.cs`](src/SealedGod.Wfc/Tiles.cs). |
| `AdjacencyRules.CanTraverse()` | [`AdjacencyRules.cs`](src/SealedGod.Wfc/AdjacencyRules.cs) | Check whether a player or enemy can cross a shared tile edge. |
| `RoomAnalyzer.Find()` | [`RoomAnalysis.cs`](src/SealedGod.Wfc/RoomAnalysis.cs) | Find room footprints for gameplay and object placement. |
| `GlobalMapValidator.Evaluate()` and `CorridorAnalyzer.Analyze()` | [`GlobalValidation.cs`](src/SealedGod.Wfc/GlobalValidation.cs), [`CorridorAnalysis.cs`](src/SealedGod.Wfc/CorridorAnalysis.cs) | Inspect reachability, path length, and corridors when debugging a map. |

Edit [`tiles.milestone2.v3.json`](config/tiles.milestone2.v3.json) to change tile
weights, modules, sockets, or movement openings. [`WfcSolver.SolveAttempt()`](src/SealedGod.Wfc/WfcSolver.cs)
collapses and propagates local tile constraints for a single attempt. The gameplay
entry point is `CourseGenerator.Generate()`, which also applies the global checks.
[`MapSession.cs`](src/SealedGod.Viewer/MapSession.cs) and
[`MapRenderer.cs`](src/SealedGod.Viewer/MapRenderer.cs) show how the Windows viewer
uses the core for sprite mapping, path overlays, and PNG/JSON export.
