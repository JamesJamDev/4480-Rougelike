using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace SealedGod.Wfc
{
    /// <summary>Loaded tile data and its audited local rules. Sockets describe geometry, not image pixels.</summary>
    public sealed class TileSetModel
    {
        private readonly string[][]? sockets;
        private readonly string[] modules;
        public TileRegistry Registry { get; }
        public AdjacencyRules Rules { get; }
        public string Matching { get; }
        public string? BoundaryTileId { get; }
        public IReadOnlyDictionary<string, string> SocketMates { get; }
        internal TileSetModel(TileRegistry registry, string matching, string[][]? socketData, string[] moduleData, string? boundaryTileId,
            IEnumerable<KeyValuePair<string, string>>? socketPairs)
        {
            Registry = registry; Matching = matching; modules = (string[])moduleData.Clone();
            var mates = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in socketPairs ?? Enumerable.Empty<KeyValuePair<string, string>>())
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value) || pair.Key == pair.Value
                    || mates.ContainsKey(pair.Key) || mates.ContainsKey(pair.Value)) throw new ArgumentException("Socket pairs must contain distinct, nonempty, nonrepeated labels.");
                mates.Add(pair.Key, pair.Value); mates.Add(pair.Value, pair.Key);
            }
            SocketMates = new ReadOnlyDictionary<string, string>(mates);
            if (matching != "sockets" && mates.Count > 0) throw new ArgumentException("Socket pairs require matching='sockets'.");
            BoundaryTileId = boundaryTileId;
            if (boundaryTileId != null)
            {
                var tile = registry[registry.IndexOf(boundaryTileId)];
                if (tile.Walkable || tile.Openings != Openings.None) throw new ArgumentException("Virtual outside tile must be nonwalkable and closed.");
            }
            if (matching == "openings") { Rules = AdjacencyRules.MatchOpenings(registry); return; }
            if (socketData == null || socketData.Length != registry.Count
                || socketData.Any(s => s == null || s.Length != 4 || s.Any(string.IsNullOrWhiteSpace)))
                throw new ArgumentException("Socket matching requires four nonempty sockets per tile in N,E,S,W order.");
            sockets = socketData.Select(s => (string[])s.Clone()).ToArray();
            var rows = new List<AdjacencyRow>();
            for (int a = 0; a < registry.Count; a++) for (int d = 0; d < 4; d++)
            {
                var direction = (Direction)d;
                var ids = new List<string>();
                for (int b = 0; b < registry.Count; b++)
                    if (SocketsMatch(sockets[a][d], sockets[b][(d + 2) % 4])
                        && registry[a].IsOpen(direction) == registry[b].IsOpen(direction.Opposite())
                        && (!(registry[a].Walkable && registry[b].Walkable) || registry[a].IsOpen(direction))) ids.Add(registry[b].Id);
                rows.Add(new AdjacencyRow(registry[a].Id, direction, ids));
            }
            Rules = AdjacencyRules.FromExplicit(registry, rows);
        }
        public string? Socket(int index, Direction direction)
        { Directions.Validate(direction); return sockets == null ? null : sockets[index][(int)direction]; }
        public string Module(int index) => modules[index];
        public bool SocketsMatch(string a, string b) => SocketMates.TryGetValue(a, out string? mate) ? mate == b : a == b;
    }
}
