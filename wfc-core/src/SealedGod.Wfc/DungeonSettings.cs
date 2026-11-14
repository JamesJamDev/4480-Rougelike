using System;
using System.Collections.Generic;
using System.Linq;

namespace SealedGod.Wfc
{
    public readonly struct GridPoint : IEquatable<GridPoint>
    {
        public int X { get; }
        public int Y { get; }
        public GridPoint(int x, int y) { X = x; Y = y; }
        public bool Equals(GridPoint other) => X == other.X && Y == other.Y;
        public override bool Equals(object? obj) => obj is GridPoint point && Equals(point);
        public override int GetHashCode() => unchecked(X * 397 ^ Y);
        public override string ToString() => $"({X},{Y})";
    }

    /// <summary>Intersect every cell in a rectangle with the named domain; never overwrite an earlier restriction.</summary>
    public sealed class PreconstraintRegion
    {
        public string Name { get; }
        public int X { get; }
        public int Y { get; }
        public int Width { get; }
        public int Height { get; }
        public IReadOnlyList<string> AllowedTileIds { get; }
        public PreconstraintRegion(string name, int x, int y, int width, int height, IEnumerable<string> allowedTileIds)
        {
            if (string.IsNullOrWhiteSpace(name) || width <= 0 || height <= 0)
                throw new ArgumentException("Region needs a name and positive dimensions.");
            var ids = (allowedTileIds ?? throw new ArgumentNullException(nameof(allowedTileIds))).ToArray();
            if (ids.Length == 0 || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                throw new ArgumentException("Region domain must contain unique, nonempty tile IDs.");
            Name = name; X = x; Y = y; Width = width; Height = height;
            AllowedTileIds = Array.AsReadOnly(ids);
        }
    }

    public sealed class DungeonSettings
    {
        public int Width { get; }
        public int Height { get; }
        public uint Seed { get; }
        /// <summary>Retries AFTER the first attempt. Total attempt budget = MaxRetries + 1.</summary>
        public int MaxRetries { get; }
        public GridPoint Entry { get; }
        public GridPoint Exit { get; }
        public bool IncludeHazards { get; }
        public string EntryTileId { get; }
        public string ExitTileId { get; }
        public string FloorTileId { get; }
        public bool UsesDefaultSafeRooms { get; }
        public int EntrySafeRadius { get; }
        public int ExitSafeRadius { get; }
        public string? BoundaryTileId { get; }
        public IReadOnlyList<PreconstraintRegion> Regions { get; }

        public DungeonSettings(int width = 32, int height = 32, uint seed = 4480, int maxRetries = 8,
            GridPoint? entry = null, GridPoint? exit = null, bool includeHazards = false,
            bool useDefaultSafeRooms = true, IEnumerable<PreconstraintRegion>? preconstraints = null,
            string entryTileId = "entry", string exitTileId = "exit", string floorTileId = "room_floor",
            int entrySafeRadius = 2, int exitSafeRadius = 1, string? boundaryTileId = null)
        {
            if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue)
                throw new ArgumentException("Map dimensions must be positive and fit in an Int32 cell array.");
            if (maxRetries < 0 || maxRetries > 10000) throw new ArgumentOutOfRangeException(nameof(maxRetries), "Expected 0..10000 retries.");
            if (entrySafeRadius < 0 || exitSafeRadius < 0 || entrySafeRadius > 10000 || exitSafeRadius > 10000)
                throw new ArgumentException("Safe room radii must be in 0..10000.");
            if (useDefaultSafeRooms && (entrySafeRadius < 2 || exitSafeRadius < 1))
                throw new ArgumentException("Default entry/exit safe rooms require radii of at least 2/1 (5x5 / 3x3).");
            Width = width; Height = height; Seed = seed; MaxRetries = maxRetries;
            Entry = entry ?? new GridPoint(4, 4); Exit = exit ?? new GridPoint(27, 27);
            if (!Contains(Entry) || !Contains(Exit) || Entry.Equals(Exit))
                throw new ArgumentException("Entry/exit must be distinct in-bounds coordinates.");
            IncludeHazards = includeHazards; EntryTileId = entryTileId; ExitTileId = exitTileId;
            FloorTileId = floorTileId; UsesDefaultSafeRooms = useDefaultSafeRooms;
            EntrySafeRadius = entrySafeRadius; ExitSafeRadius = exitSafeRadius;
            BoundaryTileId = boundaryTileId;
            var regions = new List<PreconstraintRegion>();
            if (useDefaultSafeRooms)
            {
                regions.Add(new PreconstraintRegion("entry safe room", Entry.X - entrySafeRadius, Entry.Y - entrySafeRadius,
                    entrySafeRadius * 2 + 1, entrySafeRadius * 2 + 1, new[] { floorTileId, entryTileId }));
                regions.Add(new PreconstraintRegion("exit safe room", Exit.X - exitSafeRadius, Exit.Y - exitSafeRadius,
                    exitSafeRadius * 2 + 1, exitSafeRadius * 2 + 1, new[] { floorTileId, exitTileId }));
            }
            if (preconstraints != null) regions.AddRange(preconstraints);
            foreach (var region in regions)
            {
                if (region == null) throw new ArgumentException("Null preconstraint region.");
                if (region.X < 0 || region.Y < 0 || (long)region.X + region.Width > width || (long)region.Y + region.Height > height)
                    throw new ArgumentException($"Preconstraint '{region.Name}' extends outside the map; rooms are not clipped.");
            }
            Regions = Array.AsReadOnly(regions.ToArray());
        }
        public bool Contains(GridPoint point) => point.X >= 0 && point.X < Width && point.Y >= 0 && point.Y < Height;

        internal void Validate(TileRegistry registry)
        {
            if (BoundaryTileId != null)
            {
                var boundary = registry[registry.IndexOf(BoundaryTileId)];
                if (boundary.Walkable || boundary.Openings != Openings.None) throw new ArgumentException("Virtual outside tile must be nonwalkable and closed.");
            }
            int entry = registry.IndexOf(EntryTileId), exit = registry.IndexOf(ExitTileId);
            if (registry[entry].Role != TileRole.Entry || registry[exit].Role != TileRole.Exit
                || registry.Tiles.Count(t => t.Role == TileRole.Entry) != 1 || registry.Tiles.Count(t => t.Role == TileRole.Exit) != 1)
                throw new ArgumentException("Registry must contain exactly one entry state and one exit state with the configured IDs.");
            if (UsesDefaultSafeRooms)
            {
                var floor = registry[registry.IndexOf(FloorTileId)];
                if (!floor.Walkable || floor.IsHazard || floor.Role != TileRole.Ordinary || floor.Openings != (Openings)15)
                    throw new ArgumentException("Default safe-room floor must be ordinary, walkable, nonhazardous and open in all four directions.");
            }
            foreach (var region in Regions)
            foreach (string id in region.AllowedTileIds) registry.IndexOf(id);
        }
    }
}
