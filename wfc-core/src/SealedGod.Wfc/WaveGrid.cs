using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SealedGod.Wfc
{
    public sealed class WaveCell
    {
        private readonly bool[] candidates;
        public int Count { get; private set; }
        internal WaveCell(int tileCount, IEnumerable<int> initial)
        {
            candidates = new bool[tileCount];
            foreach (int index in initial)
            {
                if (index < 0 || index >= tileCount) throw new ArgumentOutOfRangeException(nameof(initial));
                if (!candidates[index]) { candidates[index] = true; Count++; }
            }
        }
        public IReadOnlyList<int> Candidates => Array.AsReadOnly(Enumerate().ToArray());
        public bool Contains(int candidate) => candidate >= 0 && candidate < candidates.Length && candidates[candidate];
        internal IEnumerable<int> Enumerate()
        {
            for (int i = 0; i < candidates.Length; i++) if (candidates[i]) yield return i;
        }
        internal int Retain(Func<int, bool> keep)
        {
            int removed = 0;
            for (int i = 0; i < candidates.Length; i++)
                if (candidates[i] && !keep(i)) { candidates[i] = false; Count--; removed++; }
            return removed;
        }
    }

    public sealed class WaveGrid
    {
        private readonly WaveCell[] cells;
        public int Width { get; }
        public int Height { get; }
        public int TileCount { get; }
        public int CellCount => cells.Length;
        public WaveCell this[int x, int y] => cells[Index(x, y)];
        internal WaveCell At(int index) => cells[index];
        public WaveGrid(int width, int height, int tileCount, IEnumerable<int>? initialCandidates = null)
        {
            if (width <= 0 || height <= 0 || tileCount <= 0 || (long)width * height > int.MaxValue)
                throw new ArgumentException("Wave dimensions and tile count must be positive.");
            Width = width; Height = height; TileCount = tileCount;
            var initial = (initialCandidates ?? Enumerable.Range(0, tileCount)).ToArray();
            cells = new WaveCell[width * height];
            for (int i = 0; i < cells.Length; i++) cells[i] = new WaveCell(tileCount, initial);
        }
        private int Index(int x, int y)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height) throw new ArgumentOutOfRangeException("Cell coordinate");
            return y * Width + x;
        }
        /// <summary>Domain intersection, including on singleton cells. Conflicts produce an empty domain.</summary>
        public int Restrict(int x, int y, IEnumerable<int> allowedCandidates)
        {
            if (allowedCandidates == null) throw new ArgumentNullException(nameof(allowedCandidates));
            var allowed = new bool[TileCount];
            foreach (int index in allowedCandidates)
            {
                if (index < 0 || index >= TileCount) throw new ArgumentOutOfRangeException(nameof(allowedCandidates));
                allowed[index] = true;
            }
            return this[x, y].Retain(index => allowed[index]);
        }
    }

    public sealed class PropagationResult
    {
        public bool Success { get; }
        public int RemovedCandidates { get; }
        public string? FailureReason { get; }
        internal PropagationResult(bool success, int removed, string? reason = null)
        { Success = success; RemovedCandidates = removed; FailureReason = reason; }
    }

    public static class ConstraintPropagator
    {
        /// <summary>Queue to a fixed point. changedCells is valid only after restricting an already arc-consistent wave.</summary>
        public static PropagationResult Propagate(WaveGrid grid, AdjacencyRules rules, IEnumerable<GridPoint>? changedCells = null, CancellationToken cancellationToken = default)
        {
            if (grid == null || rules == null) throw new ArgumentNullException();
            if (grid.TileCount != rules.Registry.Count) throw new ArgumentException("Wave/rule tile counts differ.");
            var queue = new Queue<int>();
            var queued = new bool[grid.CellCount];
            for (int i = 0; i < grid.CellCount; i++)
            {
                if (grid.At(i).Count == 0) return new PropagationResult(false, 0, $"Contradiction: empty domain at ({i % grid.Width},{i / grid.Width}).");
                if (changedCells == null) { queue.Enqueue(i); queued[i] = true; }
            }
            if (changedCells != null)
            {
                foreach (var point in changedCells)
                {
                    _ = grid[point.X, point.Y]; // Validate public coordinates before computing a flat index.
                    int index = point.Y * grid.Width + point.X;
                    if (!queued[index]) { queue.Enqueue(index); queued[index] = true; }
                }
            }
            int removed = 0;
            while (queue.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int source = queue.Dequeue(); queued[source] = false;
                int x = source % grid.Width, y = source / grid.Width;
                var sourceCell = grid.At(source);
                for (int d = 0; d < 4; d++)
                {
                    var direction = (Direction)d;
                    int nx = x + direction.Dx(), ny = y + direction.Dy();
                    if (nx < 0 || nx >= grid.Width || ny < 0 || ny >= grid.Height) continue;
                    int target = ny * grid.Width + nx;
                    var targetCell = grid.At(target);
                    int changes = targetCell.Retain(b =>
                    {
                        foreach (int a in sourceCell.Enumerate()) if (rules.IsAllowed(a, b, direction)) return true;
                        return false;
                    });
                    removed += changes;
                    if (targetCell.Count == 0)
                        return new PropagationResult(false, removed, $"Contradiction at ({nx},{ny}): no support from ({x},{y}) toward {direction}.");
                    if (changes > 0 && !queued[target]) { queue.Enqueue(target); queued[target] = true; }
                }
            }
            return new PropagationResult(true, removed);
        }
    }
}
