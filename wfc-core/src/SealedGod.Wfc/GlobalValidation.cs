using System;
using System.Collections.Generic;
using System.Linq;

namespace SealedGod.Wfc.Validation
{
    public sealed class GlobalValidationResult
    {
        public const double RequiredReachableFraction = 0.70;
        public const int RequiredPathLength = 30;
        public int WalkableCells { get; }
        public int ReachableCells { get; }
        public int ShortestPath { get; }
        public bool HasPath => ShortestPath >= 0;
        public double ReachableFraction => WalkableCells == 0 ? 0 : (double)ReachableCells / WalkableCells;
        public bool AllWalkableReachable => WalkableCells > 0 && ReachableCells == WalkableCells;
        public bool IsValid => HasPath && ReachableFraction >= RequiredReachableFraction && ShortestPath >= RequiredPathLength;
        public IReadOnlyList<string> Failures { get; }
        internal GlobalValidationResult(int walkable, int reachable, int shortest)
        {
            WalkableCells = walkable; ReachableCells = reachable; ShortestPath = shortest;
            var errors = new List<string>();
            if (!HasPath) errors.Add("No traversable entrance-to-exit path.");
            if (ReachableFraction < RequiredReachableFraction) errors.Add("Less than 70% of walkable cells are reachable.");
            if (HasPath && shortest < RequiredPathLength) errors.Add("Shortest path is less than 30 movement steps.");
            Failures = Array.AsReadOnly(errors.ToArray());
        }
    }

    /// <summary>Read-only BFS assessment. This class cannot change tiles or call the WFC solver.</summary>
    public static class GlobalMapValidator
    {
        public static GlobalValidationResult Evaluate(DungeonMap map, AdjacencyRules rules, GridPoint entry, GridPoint exit)
        {
            if (map == null || rules == null) throw new ArgumentNullException();
            if (!ReferenceEquals(map.Registry, rules.Registry)) throw new ArgumentException("Map and rules must share a registry.");
            if (entry.Equals(exit) || entry.X < 0 || entry.X >= map.Width || entry.Y < 0 || entry.Y >= map.Height
                || exit.X < 0 || exit.X >= map.Width || exit.Y < 0 || exit.Y >= map.Height) throw new ArgumentException("Invalid terminal coordinates.");
            int walkable = 0; for (int y = 0; y < map.Height; y++) for (int x = 0; x < map.Width; x++) if (map[x, y].Walkable) walkable++;
            var distance = Enumerable.Repeat(-1, map.Width * map.Height).ToArray();
            var queue = new Queue<GridPoint>(); int reachable = 0;
            if (map[entry.X, entry.Y].Walkable) { queue.Enqueue(entry); distance[entry.Y * map.Width + entry.X] = 0; }
            while (queue.Count > 0)
            {
                var p = queue.Dequeue(); reachable++;
                for (int d = 0; d < 4; d++)
                {
                    var direction = (Direction)d; int x = p.X + direction.Dx(), y = p.Y + direction.Dy();
                    if (x < 0 || x >= map.Width || y < 0 || y >= map.Height || distance[y * map.Width + x] >= 0) continue;
                    if (!rules.CanTraverse(map.GetTileIndex(p.X, p.Y), map.GetTileIndex(x, y), direction)) continue;
                    distance[y * map.Width + x] = distance[p.Y * map.Width + p.X] + 1; queue.Enqueue(new GridPoint(x, y));
                }
            }
            return new GlobalValidationResult(walkable, reachable, distance[exit.Y * map.Width + exit.X]);
        }
    }
}
