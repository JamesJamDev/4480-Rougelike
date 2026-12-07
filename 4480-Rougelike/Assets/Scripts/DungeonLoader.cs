using System;
using System.Collections.Generic;
using System.Threading;
using SealedGod.Wfc;
using SealedGod.Wfc.Generation;
using SealedGod.Wfc.Integration;
using UnityEngine;
using UnityEngine.Tilemaps;

public class DungeonLoader : MonoBehaviour
{
    [Header("Generation")]
    [SerializeField] uint seed = 4480;
    [SerializeField] bool includeHazards = false;

    [Header("Scene")]
    [SerializeField] Tilemap tilemap;
    [SerializeField] Transform player;
    [SerializeField] Transform exitMarker;

    [Header("Tiles")]
    [SerializeField] TileBase floorTile;
    [SerializeField] TileBase wallTile;
    [SerializeField] TileBase corridorTile;
    [SerializeField] TileBase hazardTile;

    WfcDungeonGenerator generator;
    CancellationTokenSource cts;

    async void Start()
    {
        generator = new WfcDungeonGenerator();
        cts = new CancellationTokenSource();

        try
        {
            await Generate(seed);
        }
        catch (OperationCanceledException) { }
    }

    void OnDestroy()
    {
        cts?.Cancel();
        cts?.Dispose();
    }

    public async System.Threading.Tasks.Task Generate(uint newSeed)
    {
        var settings = generator.CreateSettings(newSeed, includeHazards);
        var result = await generator.GenerateAsync(settings, 50, cts.Token);

        var map = result.Map;
        if (map == null)
        {
            Debug.LogWarning($"WFC failed for seed {newSeed}: {result.FailureReason}");
            return;
        }

        // Back on the main thread here, so it's safe to touch Unity objects.
        Build(map, settings);
    }

    void Build(DungeonMap map, DungeonSettings settings)
    {
        var model = generator.Model;
        tilemap.ClearAllTiles();
        var seen = new HashSet<string>();

        for (int y = 0; y < map.Height; y++)
        for (int x = 0; x < map.Width; x++)
        {
            var tile = map[x, y];
            string module = model.Module(map.GetTileIndex(x, y));

            if (seen.Add($"{tile.Id} | {module} | {tile.VisualCategory}"))
                Debug.Log($"Tile: {tile.Id} | module: {module} | visual: {tile.VisualCategory} | walkable: {tile.Walkable}");

            tilemap.SetTile(new Vector3Int(x, -y, 0), PickTile(tile.Walkable, module));
        }

        // Same Y flip as the tiles (grid y goes south, Unity y goes up).
        // Add 0.5 to land in the middle of the cell.
        if (player) player.position = CellCenter(settings.Entry.X, settings.Entry.Y);
        if (exitMarker) exitMarker.position = CellCenter(settings.Exit.X, settings.Exit.Y);
    }

    TileBase PickTile(bool walkable, string module)
    {
        if (module == "corridor") return corridorTile;
        if (!walkable) return wallTile;   // refine with tile.VisualCategory for lava/void
        return floorTile;
    }

    Vector3 CellCenter(int x, int y) =>
        tilemap.GetCellCenterWorld(new Vector3Int(x, -y, 0));
}