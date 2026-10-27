# WFC Core

A standalone C# Simple Tiled Wave Function Collapse generator. The core targets .NET Standard 2.1; the demo and tests target .NET 8. No Unity or third-party packages are required.

## Run

Requires a .NET 8 SDK, or a newer SDK with .NET 8 targeting packs and runtime. From the repository root:

```powershell
cd wfc-core
dotnet build SealedGod.Wfc.sln -c Release
dotnet run --project demo/SealedGod.Wfc.Demo -c Release --no-build -- --seed 4480
dotnet run --project tests/SealedGod.Wfc.Tests -c Release --no-build -- --seeds 256
```

Tests use an executable assertion runner. Run them with `dotnet run`, not `dotnet test`.

## Structure

- `src/SealedGod.Wfc/`: solver, tiles, adjacency rules, settings and results.
- `demo/SealedGod.Wfc.Demo/`: ASCII maps and generation diagnostics.
- `tests/SealedGod.Wfc.Tests/`: automated tests and seed stability checks.
- `config/tiles.proposed.json`: editable tile definitions and weights.
- `scripts/verify.ps1`: build, test and save demo output.
- `artifacts/`: example maps and test results.

## Configuration

Defaults: 32x32 cells, entry at `(4,4)` with a 5x5 safe room, exit at `(27,27)` with a 3x3 safe area, and hazards disabled. Coordinates are zero-based, with x increasing right and y increasing down.

The proposed tile set contains 21 states covering walls, directional corridors, junctions, room floors, hazards and terminals. Edit the JSON to change weights, walkability, directional openings and visual categories.

```powershell
dotnet run --project demo/SealedGod.Wfc.Demo -c Release --no-build -- --seed 12345 --tiles config/tiles.proposed.json --hazards
```

Use `--help` for dimensions, terminal positions, safe-room radii and retry options. Output includes the map, attempt seeds, state counts, contradictions, timing and final local validation.

## API

```csharp
using SealedGod.Wfc;

var tiles = TileSetLoader.LoadProposed();
var solver = new WfcSolver(tiles, AdjacencyRules.MatchOpenings(tiles));
var result = new DungeonGenerator(solver).Generate(new DungeonSettings(seed: 4480));
// result.Map is available only when result.Success is true.
```

Use `SolveAttempt(settings, attemptSeed)` for a single candidate and `PreconstraintRegion` for additional rectangular constraints.

## Behavior

- MRV selection, seeded tie breaking, weighted collapse and queue-based propagation.
- Strict facing-opening matching, closed outer boundaries and unique fixed terminals. Conflicting constraints fail explicitly.
- `CanTraverse` checks compatibility, walkability and openings; visual adjacency alone does not imply movement.
- Identical configuration, tile order and seed reproduce the layout. Retries use distinct recorded seeds; eight retries allow at most nine attempts.
- Success guarantees local constraints only. Global connectivity and path-length validation remain external. Backtracking and map repair are not implemented.

For future Unity integration, keep this module outside `Assets` and reference the compiled .NET Standard 2.1 library through a separate adapter.
