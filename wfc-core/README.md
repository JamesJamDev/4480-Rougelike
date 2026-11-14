# Dungeon Generator

On Windows with the .NET 8 SDK, double-click `Start-Dungeon.cmd`.
The first map uses seed `4480`.

- Enter a seed and click **Generate**, or click **Random** for a new seed.
- To add lava and void, open **Advanced**, check **Lava and void**, and generate again.
- Click **Save PNG** for the map image or **Save JSON** for the tile data.

Keep **Room connected** selected to require all rooms to be reachable. If no map is found, try another seed.

## Use the WFC core from C#

The generator is a .NET Standard 2.1 library. Add a project reference to
[`SealedGod.Wfc.csproj`](src/SealedGod.Wfc/SealedGod.Wfc.csproj) from your .NET project.
For Unity, build the core and copy the resulting DLL into your Unity project's
`Assets/Plugins/` folder:

```powershell
dotnet build .\src\SealedGod.Wfc\SealedGod.Wfc.csproj -c Release
```

Run the command from `wfc-core/`. The DLL is in
`src/SealedGod.Wfc/bin/Release/netstandard2.1/`. It contains the default tile rules.
In Unity, reference the DLL from your gameplay assembly if its assembly definition
uses **Override References**.
Your game can use the returned grid to render tiles, handle movement, and place game objects.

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

### Where to make changes

| File | Responsibility |
| --- | --- |
| [`tiles.milestone2.v3.json`](config/tiles.milestone2.v3.json) and [`TileSetLoader.cs`](src/SealedGod.Wfc/TileSetLoader.cs) | Tile weights, modules, sockets, and movement openings. Use `LoadModel(stream)` to test an edited rule file without rebuilding the embedded profile. |
| [`WfcSolver.cs`](src/SealedGod.Wfc/WfcSolver.cs) and [`WaveGrid.cs`](src/SealedGod.Wfc/WaveGrid.cs) | Start with a set of possible tiles per cell, choose a cell with the fewest remaining candidates, select a tile by weight, and propagate constraints. An empty candidate set ends the attempt. |
| [`CourseGenerator.cs`](src/SealedGod.Wfc/CourseGenerator.cs), [`GlobalValidation.cs`](src/SealedGod.Wfc/GlobalValidation.cs), and [`CorridorAnalysis.cs`](src/SealedGod.Wfc/CorridorAnalysis.cs) | Retry failed attempts, check reachability and path length, and validate room-to-room corridors. |
| [`MapSession.cs`](src/SealedGod.Viewer/MapSession.cs) and [`MapRenderer.cs`](src/SealedGod.Viewer/MapRenderer.cs) | Example consumer for path overlays, sprite mapping, and PNG/JSON export. Use the core project for your own renderer and game rules. |
