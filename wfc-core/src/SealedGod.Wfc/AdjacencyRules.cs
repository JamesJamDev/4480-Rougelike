using System;
using System.Collections.Generic;
using System.Linq;

namespace SealedGod.Wfc
{
    public sealed class AdjacencyRow
    {
        public string TileId { get; }
        public Direction Direction { get; }
        public IReadOnlyList<string> AllowedNeighborIds { get; }
        public AdjacencyRow(string tileId, Direction direction, IEnumerable<string> allowedNeighborIds)
        {
            TileId = tileId;
            Directions.Validate(direction);
            Direction = direction;
            AllowedNeighborIds = Array.AsReadOnly((allowedNeighborIds ?? throw new ArgumentNullException(nameof(allowedNeighborIds))).ToArray());
        }
    }

    public sealed class AdjacencyRules
    {
        private readonly bool[,,] allowed;
        public TileRegistry Registry { get; }

        private AdjacencyRules(TileRegistry registry, bool[,,] table)
        {
            Registry = registry; allowed = table;
            for (int a = 0; a < registry.Count; a++)
            for (int d = 0; d < 4; d++)
            {
                bool supported = false;
                for (int b = 0; b < registry.Count; b++)
                {
                    if (table[a, d, b] != table[b, (d + 2) % 4, a])
                        throw new ArgumentException($"Nonreciprocal rule: {registry[a].Id} {(Direction)d} {registry[b].Id}.");
                    if (!table[a, d, b]) continue;
                    supported = true;
                    if (registry[a].IsOpen((Direction)d) != registry[b].IsOpen(((Direction)d).Opposite()))
                        throw new ArgumentException("Explicit rule connects mismatched openings.");
                }
                if (!supported) throw new ArgumentException($"Missing support for {registry[a].Id} {(Direction)d}.");
            }
        }

        /// <summary>Auditable rule: adjacent facing openings must be equal (open/open or closed/closed).</summary>
        public static AdjacencyRules MatchOpenings(TileRegistry registry)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var table = new bool[registry.Count, 4, registry.Count];
            for (int a = 0; a < registry.Count; a++)
            for (int d = 0; d < 4; d++)
            for (int b = 0; b < registry.Count; b++)
                table[a, d, b] = registry[a].IsOpen((Direction)d) == registry[b].IsOpen(((Direction)d).Opposite());
            return new AdjacencyRules(registry, table);
        }

        /// <summary>Optional stricter table. Every tile/direction needs exactly one row and reciprocal support.</summary>
        public static AdjacencyRules FromExplicit(TileRegistry registry, IEnumerable<AdjacencyRow> rows)
        {
            if (registry == null || rows == null) throw new ArgumentNullException(registry == null ? nameof(registry) : nameof(rows));
            var table = new bool[registry.Count, 4, registry.Count];
            var seen = new bool[registry.Count, 4];
            foreach (var row in rows)
            {
                if (row == null) throw new ArgumentException("Null adjacency row.");
                int a = registry.IndexOf(row.TileId), d = (int)row.Direction;
                if (seen[a, d]) throw new ArgumentException("Duplicate tile/direction row.");
                seen[a, d] = true;
                foreach (string neighborId in row.AllowedNeighborIds)
                {
                    int b = registry.IndexOf(neighborId);
                    if (table[a, d, b]) throw new ArgumentException("Duplicate neighbor in adjacency row.");
                    table[a, d, b] = true;
                }
            }
            for (int a = 0; a < registry.Count; a++)
            for (int d = 0; d < 4; d++)
                if (!seen[a, d]) throw new ArgumentException($"Missing rule row: {registry[a].Id} {(Direction)d}.");
            return new AdjacencyRules(registry, table);
        }

        public bool IsAllowed(int a, int b, Direction direction)
        {
            Directions.Validate(direction);
            return allowed[a, (int)direction, b];
        }
        public bool CanTraverse(int a, int b, Direction direction) =>
            IsAllowed(a, b, direction) && Registry[a].Walkable && Registry[b].Walkable
            && Registry[a].IsOpen(direction) && Registry[b].IsOpen(direction.Opposite());
    }
}
