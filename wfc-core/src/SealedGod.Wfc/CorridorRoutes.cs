using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SealedGod.Wfc.Analysis
{
    /// <summary>Read-only test for cells on a simple route between distinct room doors.</summary>
    internal static class CorridorRoutes
    {
        public static int CountNonConnecting(List<int> cells, List<(int Room, int Cell)> contacts,
            Func<int, IEnumerable<int>> neighbors, CancellationToken cancellationToken)
        {
            var roomIds = contacts.Where(c => c.Room >= 0).Select(c => c.Room).Distinct().ToArray();
            if (roomIds.Length < 2) return cells.Count;
            var indices = cells.Select((p, i) => (p, i)).ToDictionary(v => v.p, v => v.i);
            var roomNodes = roomIds.Select((r, i) => (r, i)).ToDictionary(v => v.r, v => cells.Count * 2 + v.i);
            int sink = cells.Count * 2 + roomIds.Length;
            var graph = Enumerable.Range(0, sink + 1).Select(_ => new List<Edge>()).ToArray();
            void Add(int from, int to)
            {
                var forward = new Edge(to, 1); var backward = new Edge(from, 0);
                forward.Reverse = backward; backward.Reverse = forward;
                graph[from].Add(forward); graph[to].Add(backward);
            }
            for (int i = 0; i < cells.Count; i++)
            {
                // Split cells: all vertices except the source can be used by at most one arm.
                Add(2 * i, 2 * i + 1);
                foreach (int neighbor in neighbors(cells[i]))
                    if (indices.TryGetValue(neighbor, out int j)) Add(2 * i + 1, 2 * j);
            }
            foreach (var contact in contacts.Where(c => c.Room >= 0).Distinct())
                Add(2 * indices[contact.Cell] + 1, roomNodes[contact.Room]);
            // One unit per room forces the two arms to end at different rooms.
            foreach (int room in roomNodes.Values) Add(room, sink);

            int rejected = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var list in graph) foreach (var edge in list) edge.Capacity = edge.InitialCapacity;
                int source = 2 * i + 1;
                // Two residual augmentations can reroute the first arm when needed.
                if (!Augment(graph, source, sink) || !Augment(graph, source, sink)) rejected++;
            }
            return rejected;
        }

        private static bool Augment(List<Edge>[] graph, int source, int sink)
        {
            var previous = new Edge?[graph.Length]; var visited = new bool[graph.Length];
            var queue = new Queue<int>(); queue.Enqueue(source); visited[source] = true;
            while (queue.Count > 0 && !visited[sink])
            {
                int at = queue.Dequeue();
                foreach (var edge in graph[at])
                {
                    if (edge.Capacity == 0 || visited[edge.To]) continue;
                    visited[edge.To] = true; previous[edge.To] = edge; queue.Enqueue(edge.To);
                }
            }
            if (!visited[sink]) return false;
            for (int at = sink; at != source;)
            {
                var edge = previous[at]!; edge.Capacity--; edge.Reverse!.Capacity++; at = edge.Reverse.To;
            }
            return true;
        }

        private sealed class Edge
        {
            public int To { get; }
            public int InitialCapacity { get; }
            public int Capacity { get; set; }
            public Edge? Reverse { get; set; }
            public Edge(int to, int capacity) { To = to; InitialCapacity = Capacity = capacity; }
        }
    }
}
