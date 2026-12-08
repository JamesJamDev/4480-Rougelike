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
    [SerializeField] Tilemap collisionTilemap;
    [SerializeField] Transform player;
    [SerializeField] Transform exitMarker;

    [Header("Tiles")]
    [SerializeField] TileBase floorTile;
    [SerializeField] TileBase wallTile;
    [SerializeField] TileBase corridorTile;
    [SerializeField] TileBase lavaTile;
    [SerializeField] TileBase voidTile;
    [SerializeField] Texture2D dungeonSpriteSheet;

    WfcDungeonGenerator generator;
    CancellationTokenSource cts;
    Tile collisionTile;
    Tile solidWallTile;
    Tile lavaVisualTile;
    Tile voidVisualTile;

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

        if(dungeonSpriteSheet == null)
        {
            Debug.LogError("Dungeon spritesheet is not assigned.");
            return;
        }

        PrepareVisualTiles();

        tilemap.ClearAllTiles();
        collisionTilemap.ClearAllTiles();

        // Create an invisible collision tile.
        if (collisionTile == null)
        {
            collisionTile = ScriptableObject.CreateInstance<Tile>();
            collisionTile.colliderType = Tile.ColliderType.Grid;
        }

        var seen = new HashSet<string>();

        for (int y = 0; y < map.Height; y++)
        for (int x = 0; x < map.Width; x++)
        {
            var tile = map[x, y];
            string module = model.Module(map.GetTileIndex(x, y));

            Vector3Int position = new Vector3Int(x, -y, 0);

            if (seen.Add($"{tile.Id} | {module} | {tile.VisualCategory}"))
                Debug.Log($"Tile: {tile.Id} | module: {module} | visual: {tile.VisualCategory} | walkable: {tile.Walkable}");

            // Render the visual tile.
            tilemap.SetTile(position, PickTile(tile, module));

            // Block movement through non-walkable cells.
            if (!tile.Walkable)
            {
                collisionTilemap.SetTile(position, collisionTile);
            }
        }

        // Prevent the player from leaving the dungeon.
        for (int x = -1; x <= map.Width; x++)
        {
            collisionTilemap.SetTile(
                new Vector3Int(x, 1, 0), collisionTile);

            collisionTilemap.SetTile(
                new Vector3Int(x, -map.Height, 0), collisionTile);
        }

        for (int y = 0; y < map.Height; y++)
        {
            collisionTilemap.SetTile(
                new Vector3Int(-1, -y, 0), collisionTile);

            collisionTilemap.SetTile(
                new Vector3Int(map.Width, -y, 0), collisionTile);
        }

        // Update the physical colliders immediately.
        collisionTilemap.GetComponent<TilemapCollider2D>()
            .ProcessTilemapChanges();

        if (player)
            player.position = CellCenter(settings.Entry.X, settings.Entry.Y);

        if (exitMarker)
            exitMarker.position = CellCenter(settings.Exit.X, settings.Exit.Y);
    }
    
    void PrepareVisualTiles()
    {
        if (solidWallTile != null)
            return;

        solidWallTile = CreateVisualTile(
            new Rect(0, 8, 16, 16), 16f);

        lavaVisualTile = CreateVisualTile(
            new Rect(224, 0, 32, 32), 32f);

        voidVisualTile = CreateVisualTile(
            new Rect(192, 0, 32, 32), 32f);
    }

    Tile CreateVisualTile(Rect rect, float pixelsPerUnit)
    {
        Tile tile = ScriptableObject.CreateInstance<Tile>();

        tile.sprite = Sprite.Create(
            dungeonSpriteSheet,
            rect,
            new Vector2(0.5f, 0.5f),
            pixelsPerUnit
        );

        tile.colliderType = Tile.ColliderType.None;

        return tile;
    }



    
    TileBase PickTile(TileDefinition tile, string module)
    {
        switch (tile.VisualCategory)
        {
            case "Lava":
                return lavaTile != null ? lavaTile : lavaVisualTile;

            case "Void":
                return voidTile != null ? voidTile : voidVisualTile;

            case "StoneWall":
                return solidWallTile;

            case "WoodCorridor":
                return corridorTile;

            case "WoodFloor":
                return floorTile;

            default:
                if (module == "corridor")
                    return corridorTile;

                return tile.Walkable
                    ? floorTile
                    : solidWallTile;
        }
    }


    Vector3 CellCenter(int x, int y) =>
        tilemap.GetCellCenterWorld(new Vector3Int(x, -y, 0));
}