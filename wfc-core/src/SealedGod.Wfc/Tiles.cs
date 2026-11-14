using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace SealedGod.Wfc
{
    public enum Direction { North = 0, East = 1, South = 2, West = 3 }
    [Flags]
    public enum Openings { None = 0, North = 1, East = 2, South = 4, West = 8 }
    public enum TileRole { Ordinary, Entry, Exit }

    public static class Directions
    {
        public static Direction Opposite(this Direction direction)
        {
            Validate(direction);
            return (Direction)(((int)direction + 2) % 4);
        }
        public static int Dx(this Direction direction)
        {
            Validate(direction);
            return direction == Direction.East ? 1 : direction == Direction.West ? -1 : 0;
        }
        public static int Dy(this Direction direction)
        {
            Validate(direction);
            return direction == Direction.South ? 1 : direction == Direction.North ? -1 : 0;
        }
        internal static void Validate(Direction direction)
        {
            if ((int)direction < 0 || (int)direction > 3)
                throw new ArgumentOutOfRangeException(nameof(direction));
        }
    }

    public sealed class TileDefinition
    {
        public string Id { get; }
        public string Name { get; }
        public bool Walkable { get; }
        public double Weight { get; }
        public Openings Openings { get; }
        public TileRole Role { get; }
        public bool IsHazard { get; }
        public string? VisualCategory { get; }
        public char Symbol { get; }

        public TileDefinition(string id, string name, bool walkable, double weight, Openings openings,
            char symbol, TileRole role = TileRole.Ordinary, bool isHazard = false, string? visualCategory = null)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Tile ID and name must be nonempty.");
            if (double.IsNaN(weight) || double.IsInfinity(weight) || weight <= 0)
                throw new ArgumentException($"Tile '{id}' must have a finite positive weight.");
            if (((int)openings & ~15) != 0)
                throw new ArgumentException($"Tile '{id}' has invalid opening flags.");
            if (!walkable && openings != Openings.None)
                throw new ArgumentException($"Nonwalkable tile '{id}' cannot have traversable openings.");
            if (!Enum.IsDefined(typeof(TileRole), role)) throw new ArgumentException("Invalid tile role.");
            if (role != TileRole.Ordinary && (!walkable || isHazard))
                throw new ArgumentException("Entry and exit must be safe walkable tiles.");
            if (symbol < ' ' || symbol > '~') throw new ArgumentException("Symbol must be printable ASCII.");
            if ((symbol == 'E' && role != TileRole.Entry) || (symbol == 'X' && role != TileRole.Exit)
                || (role == TileRole.Entry && symbol != 'E') || (role == TileRole.Exit && symbol != 'X'))
                throw new ArgumentException("ASCII E and X are reserved for the entry and exit roles.");
            Id = id; Name = name; Walkable = walkable; Weight = weight; Openings = openings;
            Symbol = symbol; Role = role; IsHazard = isHazard; VisualCategory = visualCategory;
        }

        public bool IsOpen(Direction direction)
        {
            Directions.Validate(direction);
            return ((int)Openings & (1 << (int)direction)) != 0;
        }
    }

    public sealed class TileRegistry
    {
        private readonly ReadOnlyCollection<TileDefinition> tiles;
        private readonly Dictionary<string, int> byId = new Dictionary<string, int>(StringComparer.Ordinal);
        public IReadOnlyList<TileDefinition> Tiles => tiles;
        public int Count => tiles.Count;
        public TileDefinition this[int index] => tiles[index];

        public TileRegistry(IEnumerable<TileDefinition> definitions)
        {
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));
            var copy = definitions.ToArray();
            if (copy.Length == 0) throw new ArgumentException("Tile registry is empty.");
            double total = 0;
            for (int i = 0; i < copy.Length; i++)
            {
                var tile = copy[i] ?? throw new ArgumentException("Null tile definition.");
                if (byId.ContainsKey(tile.Id)) throw new ArgumentException($"Duplicate tile ID '{tile.Id}'.");
                byId.Add(tile.Id, i);
                total += tile.Weight;
            }
            if (double.IsInfinity(total)) throw new ArgumentException("Total tile weight overflows double.");
            tiles = Array.AsReadOnly(copy);
        }

        public int IndexOf(string id)
        {
            if (id == null || !byId.TryGetValue(id, out int index))
                throw new ArgumentException($"Unknown tile ID '{id}'.");
            return index;
        }
    }
}
