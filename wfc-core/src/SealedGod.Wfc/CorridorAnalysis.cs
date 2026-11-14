using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SealedGod.Wfc.Analysis
{
    public sealed class RoomConnection
    {
        public int FromRoom { get; }
        public int ToRoom { get; }
        public int CorridorCells { get; }
        internal RoomConnection(int from, int to, int cells) { FromRoom = from; ToRoom = to; CorridorCells = cells; }
    }
    public sealed class CorridorNetwork
    {
        public int Cells { get; }
        public int InternalEdges { get; }
        public int DoorContacts { get; }
        public IReadOnlyList<int> RoomIds { get; }
        public int RepeatedRoomContacts { get; }
        public int UnknownContacts { get; }
        public int CycleRank => InternalEdges - Cells + 1;
        public bool HasCycle => CycleRank > 0;
        public bool ReturnsToSameRoom => RepeatedRoomContacts > 0;
        internal CorridorNetwork(int cells, int edges, List<(int Room, int Cell)> contacts)
        {
            Cells = cells; InternalEdges = edges; DoorContacts = contacts.Count;
            RoomIds = Array.AsReadOnly(contacts.Where(c => c.Room >= 0).Select(c => c.Room).Distinct().OrderBy(r => r).ToArray());
            RepeatedRoomContacts = contacts.Where(c => c.Room >= 0).GroupBy(c => c.Room).Sum(g => g.Count() - 1);
            UnknownContacts = contacts.Count(c => c.Room < 0);
        }
    }
    public sealed class CorridorAnalysisResult
    {
        public int CorridorCells { get; }
        public int Components => Networks.Count;
        public int DeadEndCells { get; }
        public int BranchCells { get; }
        public int TurnCells { get; }
        public int TJunctionCells { get; }
        public int CrossJunctionCells { get; }
        public int BentComponents { get; }
        public int UnattachedComponents { get; }
        public int CyclicComponents => Networks.Count(n => n.HasCycle);
        public int SelfReturningComponents => Networks.Count(n => n.ReturnsToSameRoom);
        public int UnreachableCorridorCells { get; }
        public int NonConnectingCorridorCells { get; }
        /// <summary>Every corridor cell lies on a simple corridor route between two different rooms.</summary>
        public bool AllCorridorsConnectDifferentRooms => NonConnectingCorridorCells == 0 && UnattachedComponents == 0;
        public bool OnlyRoomConnections => DeadEndCells == 0 && UnattachedComponents == 0 && CyclicComponents == 0 && SelfReturningComponents == 0;
        public IReadOnlyList<RoomConnection> Connections { get; }
        public IReadOnlyList<CorridorNetwork> Networks { get; }
        internal CorridorAnalysisResult(int cells, int dead, int turns, int tees, int crosses, int bends, int unattached, int unreachable, int nonConnecting,
            List<RoomConnection> connections, List<CorridorNetwork> networks)
        {
            CorridorCells = cells; DeadEndCells = dead; TurnCells = turns; TJunctionCells = tees; CrossJunctionCells = crosses;
            BranchCells = tees + crosses; BentComponents = bends; UnattachedComponents = unattached; UnreachableCorridorCells = unreachable;
            NonConnectingCorridorCells = nonConnecting;
            Connections = Array.AsReadOnly(connections.ToArray()); Networks = Array.AsReadOnly(networks.ToArray());
        }
    }

    /// <summary>Read-only corridor networks. Turns/junctions are valid when they connect distinct rooms without corridor-only cycles or repeated room contacts.</summary>
    public static class CorridorAnalyzer
    {
        public static bool CanAnalyze(TileSetModel model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            return Enumerable.Range(0, model.Registry.Count).All(i => !model.Registry[i].Walkable
                || model.Module(i) == "room" || model.Module(i) == "corridor");
        }
        public static CorridorAnalysisResult Analyze(DungeonMap map, TileSetModel model, GridPoint entry, CancellationToken cancellationToken = default)
        {
            if (map == null || model == null) throw new ArgumentNullException();
            if (!ReferenceEquals(map.Registry, model.Registry)) throw new ArgumentException("Map/model registry mismatch.");
            if (!CanAnalyze(model)) throw new ArgumentException("Topology analysis requires room/corridor module metadata on every walkable state.");
            if (entry.X < 0 || entry.X >= map.Width || entry.Y < 0 || entry.Y >= map.Height) throw new ArgumentOutOfRangeException(nameof(entry));
            var rooms = RoomAnalyzer.Find(map, model);
            bool IsCorridor(int index) => model.Module(map.GetTileIndex(index % map.Width, index / map.Width)) == "corridor";
            IEnumerable<int> Neighbors(int index)
            {
                int px = index % map.Width, py = index / map.Width;
                for (int d = 0; d < 4; d++)
                {
                    var direction = (Direction)d; int x = px + direction.Dx(), y = py + direction.Dy();
                    if (x >= 0 && x < map.Width && y >= 0 && y < map.Height
                        && model.Rules.CanTraverse(map.GetTileIndex(px, py), map.GetTileIndex(x, y), direction)) yield return y * map.Width + x;
                }
            }
            var reachable = new bool[map.Width * map.Height]; var queue = new Queue<int>();
            int origin = entry.Y * map.Width + entry.X;
            if (map[entry.X, entry.Y].Walkable) { queue.Enqueue(origin); reachable[origin] = true; }
            while (queue.Count > 0)
            {
                int p = queue.Dequeue(); foreach (int n in Neighbors(p))
                    if (!reachable[n]) { reachable[n] = true; queue.Enqueue(n); }
            }
            int total = 0, dead = 0, turns = 0, tees = 0, crosses = 0, bends = 0, unattached = 0, unreachable = 0, nonConnecting = 0;
            var visited = new bool[reachable.Length]; var connections = new List<RoomConnection>(); var networks = new List<CorridorNetwork>();
            for (int start = 0; start < visited.Length; start++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsCorridor(start) || visited[start]) continue;
                var cells = new List<int>(); var contacts = new List<(int Room, int Cell)>(); int internalHalfEdges = 0;
                queue.Enqueue(start); visited[start] = true;
                while (queue.Count > 0)
                {
                    int p = queue.Dequeue(); cells.Add(p); total++;
                    if (!reachable[p]) unreachable++;
                    int[] neighbors = Neighbors(p).ToArray();
                    if (neighbors.Length < 2) dead++;
                    else if (neighbors.Length == 3) tees++;
                    else if (neighbors.Length == 4) crosses++;
                    else if (neighbors.Length == 2 && neighbors[0] / map.Width != neighbors[1] / map.Width
                        && neighbors[0] % map.Width != neighbors[1] % map.Width) turns++;
                    foreach (int n in neighbors)
                    {
                        if (IsCorridor(n))
                        {
                            internalHalfEdges++;
                            if (!visited[n]) { visited[n] = true; queue.Enqueue(n); }
                        }
                        else
                        {
                            int room = -1;
                            for (int i = 0; i < rooms.Count; i++) if (rooms[i].Contains(n % map.Width, n / map.Width)) { room = i; break; }
                            contacts.Add((room, p));
                        }
                    }
                }
                if (!cells.All(p => p % map.Width == cells[0] % map.Width) && !cells.All(p => p / map.Width == cells[0] / map.Width)) bends++;
                var network = new CorridorNetwork(cells.Count, internalHalfEdges / 2, contacts); networks.Add(network);
                if (network.RoomIds.Count < 2 || network.UnknownContacts > 0) unattached++;
                nonConnecting += CorridorRoutes.CountNonConnecting(cells, contacts, Neighbors, cancellationToken);
                // Pair metadata describes actual corridor-only routes, not a planned connection graph.
                for (int i = 0; i < network.RoomIds.Count; i++) for (int j = i + 1; j < network.RoomIds.Count; j++)
                {
                    int fromRoom = network.RoomIds[i], toRoom = network.RoomIds[j];
                    var distances = new Dictionary<int, int>();
                    var targets = new HashSet<int>(contacts.Where(c => c.Room == toRoom).Select(c => c.Cell));
                    var search = new Queue<int>();
                    foreach (int p in contacts.Where(c => c.Room == fromRoom).Select(c => c.Cell).Distinct()) { search.Enqueue(p); distances[p] = 1; }
                    while (search.Count > 0)
                    {
                        int p = search.Dequeue();
                        if (targets.Contains(p)) { connections.Add(new RoomConnection(fromRoom, toRoom, distances[p])); break; }
                        foreach (int n in Neighbors(p)) if (IsCorridor(n) && !distances.ContainsKey(n))
                        { distances[n] = distances[p] + 1; search.Enqueue(n); }
                    }
                }
            }
            return new CorridorAnalysisResult(total, dead, turns, tees, crosses, bends, unattached, unreachable, nonConnecting, connections, networks);
        }
    }
}
