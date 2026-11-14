using System;
using System.Collections.Generic;
using System.Linq;

namespace SealedGod.Wfc.Analysis
{
    public sealed class DetectedRoom
    {
        private readonly HashSet<GridPoint> footprint;
        public int X { get; }
        public int Y { get; }
        public int Width { get; }
        public int Height { get; }
        public int Cells { get; }
        public bool IsRectangle => Cells == Width * Height;
        public bool Contains(int x, int y) => footprint.Contains(new GridPoint(x, y));
        internal DetectedRoom(List<GridPoint> cells)
        { footprint = new HashSet<GridPoint>(cells); X = cells.Min(p => p.X); Y = cells.Min(p => p.Y); Width = cells.Max(p => p.X) - X + 1; Height = cells.Max(p => p.Y) - Y + 1; Cells = cells.Count; }
    }
    /// <summary>Identifies room footprints AFTER WFC. No planning, acceptance filter or map edits.</summary>
    public static class RoomAnalyzer
    {
        public static IReadOnlyList<DetectedRoom> Find(DungeonMap map, TileSetModel model)
        {
            if (map == null || model == null) throw new ArgumentNullException();
            if (!ReferenceEquals(map.Registry, model.Registry)) throw new ArgumentException("Map and model must share a registry.");
            var visited = new bool[map.Width * map.Height]; var rooms = new List<DetectedRoom>();
            for (int y = 0; y < map.Height; y++) for (int x = 0; x < map.Width; x++)
            {
                if (visited[y * map.Width + x] || model.Module(map.GetTileIndex(x, y)) != "room") continue;
                var queue = new Queue<GridPoint>(); var cells = new List<GridPoint>();
                queue.Enqueue(new GridPoint(x, y)); visited[y * map.Width + x] = true;
                while (queue.Count > 0)
                {
                    var p = queue.Dequeue(); cells.Add(p);
                    for (int d = 0; d < 4; d++)
                    {
                        var direction = (Direction)d; int nx = p.X + direction.Dx(), ny = p.Y + direction.Dy();
                        if (nx < 0 || nx >= map.Width || ny < 0 || ny >= map.Height || visited[ny * map.Width + nx]) continue;
                        int a = map.GetTileIndex(p.X, p.Y), b = map.GetTileIndex(nx, ny);
                        string? socket = model.Socket(a, direction);
                        if (model.Module(b) != "room" || socket == "passage" || socket == "outside" || socket != model.Socket(b, direction.Opposite())) continue;
                        visited[ny * map.Width + nx] = true; queue.Enqueue(new GridPoint(nx, ny));
                    }
                }
                rooms.Add(new DetectedRoom(cells));
            }
            return Array.AsReadOnly(rooms.ToArray());
        }
    }
}
