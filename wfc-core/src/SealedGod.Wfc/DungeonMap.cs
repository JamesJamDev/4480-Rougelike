using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SealedGod.Wfc
{
    /// <summary>Immutable completed candidate; failed attempts never expose a partially generated map.</summary>
    public sealed class DungeonMap
    {
        private readonly int[] tiles;
        public int Width { get; }
        public int Height { get; }
        public TileRegistry Registry { get; }
        public DungeonMap(int width, int height, TileRegistry registry, IEnumerable<int> tileIndices)
        {
            if (registry == null || tileIndices == null) throw new ArgumentNullException();
            if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue) throw new ArgumentException("Invalid map dimensions.");
            tiles = tileIndices.ToArray();
            if (tiles.Length != width * height || tiles.Any(t => t < 0 || t >= registry.Count))
                throw new ArgumentException("Map needs exactly one valid state per cell.");
            Width = width; Height = height; Registry = registry;
        }
        public int GetTileIndex(int x, int y)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height) throw new ArgumentOutOfRangeException("Map coordinate");
            return tiles[y * Width + x];
        }
        public TileDefinition this[int x, int y] => Registry[GetTileIndex(x, y)];
        public string ToAscii()
        {
            var result = new StringBuilder();
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++) result.Append(this[x, y].Symbol);
                if (y + 1 < Height) result.Append('\n');
            }
            return result.ToString();
        }
        public IReadOnlyDictionary<string, int> CountTiles()
        {
            var counts = Registry.Tiles.ToDictionary(t => t.Id, _ => 0, StringComparer.Ordinal);
            foreach (int tile in tiles) counts[Registry[tile].Id]++;
            return new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(counts);
        }
    }

    public sealed class LocalValidationResult
    {
        public IReadOnlyList<string> Errors { get; }
        public bool IsValid => Errors.Count == 0;
        internal LocalValidationResult(List<string> errors) { Errors = Array.AsReadOnly(errors.ToArray()); }
    }

    /// <summary>Local constraints only. No connectivity, reachability, path-length or game-level acceptance criteria.</summary>
    public static class LocalMapValidator
    {
        public static LocalValidationResult Validate(DungeonMap map, AdjacencyRules rules, DungeonSettings? settings = null)
        {
            if (map == null || rules == null) throw new ArgumentNullException();
            if (!ReferenceEquals(map.Registry, rules.Registry)) throw new ArgumentException("Map/rules must use the same registry.");
            var errors = new List<string>();
            int entries = 0, exits = 0;
            for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var tile = map[x, y];
                if (tile.Role == TileRole.Entry) entries++;
                if (tile.Role == TileRole.Exit) exits++;
                if (settings != null && !settings.IncludeHazards && tile.IsHazard) errors.Add($"Disabled hazard at ({x},{y}).");
                for (int d = 0; d < 4; d++)
                {
                    var direction = (Direction)d;
                    int nx = x + direction.Dx(), ny = y + direction.Dy();
                    if (nx < 0 || nx >= map.Width || ny < 0 || ny >= map.Height)
                    {
                        if (tile.IsOpen(direction)) errors.Add($"Outward opening at ({x},{y}) {direction}.");
                        if (settings?.BoundaryTileId != null && !rules.IsAllowed(map.GetTileIndex(x, y), map.Registry.IndexOf(settings.BoundaryTileId), direction))
                            errors.Add($"Illegal virtual boundary at ({x},{y}) {direction}.");
                    }
                    else if (!rules.IsAllowed(map.GetTileIndex(x, y), map.GetTileIndex(nx, ny), direction))
                        errors.Add($"Illegal adjacency at ({x},{y}) {direction}.");
                }
            }
            if (settings != null)
            {
                if (map.Width != settings.Width || map.Height != settings.Height) errors.Add("Map/settings dimensions differ.");
                else
                {
                    if (entries != 1 || map[settings.Entry.X, settings.Entry.Y].Id != settings.EntryTileId) errors.Add("Entry not unique or at configured position.");
                    if (exits != 1 || map[settings.Exit.X, settings.Exit.Y].Id != settings.ExitTileId) errors.Add("Exit not unique or at configured position.");
                    foreach (var region in settings.Regions)
                    for (int y = region.Y; y < region.Y + region.Height; y++)
                    for (int x = region.X; x < region.X + region.Width; x++)
                        if (!region.AllowedTileIds.Contains(map[x, y].Id)) errors.Add($"Preconstraint '{region.Name}' violated at ({x},{y}).");
                }
            }
            return new LocalValidationResult(errors);
        }
    }
}
