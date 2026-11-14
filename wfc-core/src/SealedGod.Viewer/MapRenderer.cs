using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;
using SealedGod.Wfc;

namespace SealedGod.Viewer;

internal sealed class MapRenderer : IDisposable
{
    public const int CellPixels = 48;
    private readonly Bitmap sheet;
    private readonly Dictionary<string, Point[]> variants = new();
    private readonly Point horizontalBorder, verticalBorder;
    public static readonly Color SolidBackground = Color.FromArgb(9, 13, 19);
    public MapRenderer()
    {
        sheet = new Bitmap(MapSession.SpritePath);
        using var mapping = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "sprite-map.json")));
        if (sheet.Width != 256 || sheet.Height != 32 || mapping.RootElement.GetProperty("spriteSize").GetInt32() != 16)
            throw new InvalidDataException("Expected the Milestone 1 256 x 32 sprite sheet with 16 x 16 sprites.");
        foreach (string kind in new[] { "wall", "floor", "corridor", "lava", "void" })
            variants.Add(kind, mapping.RootElement.GetProperty(kind).EnumerateArray()
                .Select(c => new Point(c[0].GetInt32(), c[1].GetInt32())).ToArray());
        var borders = mapping.RootElement.GetProperty("corridorBorders");
        horizontalBorder = new Point(borders.GetProperty("horizontal")[0].GetInt32(), borders.GetProperty("horizontal")[1].GetInt32());
        verticalBorder = new Point(borders.GetProperty("vertical")[0].GetInt32(), borders.GetProperty("vertical")[1].GetInt32());
        if (variants.Values.Any(a => a.Length == 0 || a.Any(p => p.X < 0 || p.X >= 16 || p.Y < 0 || p.Y >= 2)))
            throw new InvalidDataException("Invalid sprite crop.");
    }

    private void DrawCell(Graphics g, TileDefinition tile, bool corridor, int x, int y, int pixelX, int pixelY)
    {
        string kind = corridor ? "wall" : tile.VisualCategory == "Lava" ? "lava" : tile.VisualCategory == "Void" ? "void" : tile.Walkable ? "floor" : "wall";
        var choices = variants[kind];
        // Coordinate-based decorative variation never consumes the WFC random stream.
        for (int sy = 0; sy < 3; sy++) for (int sx = 0; sx < 3; sx++)
        {
            Point crop = choices[((x * 3 + sx) * 3 + (y * 3 + sy) * 5) % choices.Length];
            g.DrawImage(sheet, new Rectangle(pixelX + sx * 16, pixelY + sy * 16, 16, 16),
                crop.X * 16, crop.Y * 16, 16, 16, GraphicsUnit.Pixel);
        }
        if (corridor) DrawCorridor(g, tile, x, y, pixelX, pixelY);
    }

    private void DrawCorridor(Graphics g, TileDefinition tile, int x, int y, int px, int py)
    {
        // The authored wooden corridor occupies atlas columns 8..11. Gray tiles are WALLS.
        // Render wood over the wall backing, extending only through logical openings.
        int left = tile.IsOpen(Direction.West) ? 0 : 7, top = tile.IsOpen(Direction.North) ? 0 : 7;
        int right = tile.IsOpen(Direction.East) ? 48 : 41, bottom = tile.IsOpen(Direction.South) ? 48 : 41;
        var saved = g.Save(); g.SetClip(new Rectangle(px + left, py + top, right - left, bottom - top));
        for (int sy = 0; sy < 3; sy++) for (int sx = 0; sx < 3; sx++)
        {
            Point[] choices = variants["corridor"];
            var crop = choices[((x * 3 + sx) * 3 + (y * 3 + sy) * 5) % choices.Length];
            g.DrawImage(sheet, new Rectangle(px + sx * 16, py + sy * 16, 16, 16), crop.X * 16, crop.Y * 16, 16, 16, GraphicsUnit.Pixel);
        }
        g.Restore(saved);
        // Reuse the dark wood boundary pixels from the authored corridor edge sprites.
        if (!tile.IsOpen(Direction.North)) Border(new Rectangle(px + left, py + top, right - left, 1), true);
        if (!tile.IsOpen(Direction.South)) Border(new Rectangle(px + left, py + bottom - 1, right - left, 1), true);
        if (!tile.IsOpen(Direction.West)) Border(new Rectangle(px + left, py + top, 1, bottom - top), false);
        if (!tile.IsOpen(Direction.East)) Border(new Rectangle(px + right - 1, py + top, 1, bottom - top), false);
        void Border(Rectangle destination, bool horizontal)
        {
            var source = horizontal ? new Rectangle(horizontalBorder.X * 16, horizontalBorder.Y * 16, 16, 1)
                : new Rectangle(verticalBorder.X * 16 + 15, verticalBorder.Y * 16, 1, 16);
            g.DrawImage(sheet, destination, source, GraphicsUnit.Pixel);
        }
    }

    public Bitmap Render(MapSession session, bool grid = false, bool path = false, bool roomLabels = false)
    {
        var map = session.Result.Map ?? throw new InvalidOperationException("There is no completed map to render.");
        var image = new Bitmap(map.Width * CellPixels, map.Height * CellPixels, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(image);
        g.Clear(SolidBackground);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        for (int y = 0; y < map.Height; y++) for (int x = 0; x < map.Width; x++)
            DrawCell(g, map[x, y], session.Model.Module(map.GetTileIndex(x, y)) == "corridor", x, y, x * CellPixels, y * CellPixels);
        // Subtle shadows on floor edges only; no room or corridor geometry is added here.
        using var shade = new SolidBrush(Color.FromArgb(70, 0, 0, 0));
        for (int y = 0; y < map.Height; y++) for (int x = 0; x < map.Width; x++)
        {
            if (!map[x, y].Walkable || session.Model.Module(map.GetTileIndex(x, y)) == "corridor") continue;
            if (y == 0 || !map[x, y - 1].Walkable) g.FillRectangle(shade, x * CellPixels, y * CellPixels, CellPixels, 3);
            if (x == 0 || !map[x - 1, y].Walkable) g.FillRectangle(shade, x * CellPixels, y * CellPixels, 2, CellPixels);
        }
        if (grid)
        {
            using var pen = new Pen(Color.FromArgb(115, 205, 217, 235), 1);
            for (int x = 0; x <= map.Width; x++) g.DrawLine(pen, x * CellPixels, 0, x * CellPixels, image.Height - 1);
            for (int y = 0; y <= map.Height; y++) g.DrawLine(pen, 0, y * CellPixels, image.Width - 1, y * CellPixels);
        }
        if (path && session.Path.Count > 1)
        {
            using var pen = new Pen(Color.FromArgb(230, 102, 233, 230), 5) { LineJoin = LineJoin.Round };
            g.DrawLines(pen, session.Path.Select(p => new PointF((p.X + .5f) * CellPixels, (p.Y + .5f) * CellPixels)).ToArray());
        }
        using var font = new Font("Segoe UI", 11, FontStyle.Bold, GraphicsUnit.Pixel);
        using var plate = new SolidBrush(Color.FromArgb(220, 17, 24, 35));
        if (roomLabels)
            for (int i = 0; i < session.Rooms.Count; i++)
            {
                var room = session.Rooms[i]; float x = room.X * CellPixels + 5, y = room.Y * CellPixels + 5;
                g.FillRectangle(plate, x, y, 34, 20); g.DrawString("R" + (i + 1), font, Brushes.White, x + 3, y + 2);
            }
        Marker(session.Settings.Entry, "E", Color.FromArgb(51, 197, 132));
        Marker(session.Settings.Exit, "X", Color.FromArgb(69, 156, 246));
        return image;

        void Marker(GridPoint p, string label, Color color)
        {
            float x = (p.X + .5f) * CellPixels, y = (p.Y + .5f) * CellPixels;
            using var brush = new SolidBrush(color); using var textFont = new Font("Segoe UI", 21, FontStyle.Bold, GraphicsUnit.Pixel);
            g.FillRectangle(plate, x - 15, y - 17, 30, 34); g.FillRectangle(brush, x - 12, y - 14, 24, 28);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(label, textFont, Brushes.White, new RectangleF(x - 12, y - 14, 24, 28), format);
        }
    }

    public void SavePoster(MapSession session, string path, bool grid = false, bool showPath = false, bool rooms = false)
    {
        using var map = Render(session, grid, showPath, rooms);
        using var image = new Bitmap(map.Width + 64, map.Height + 192);
        using var g = Graphics.FromImage(image); g.Clear(Color.FromArgb(17, 23, 33));
        using var title = new Font("Segoe UI", 25, FontStyle.Bold, GraphicsUnit.Pixel);
        using var body = new Font("Segoe UI", 18, FontStyle.Regular, GraphicsUnit.Pixel);
        using var muted = new SolidBrush(Color.FromArgb(167, 182, 203));
        g.DrawString("TOWER OF THE SEALED GOD", title, Brushes.White, 32, 22);
        g.DrawString($"SIMPLE TILED WFC   /   {session.Result.Mode.ToString().ToUpperInvariant()}   /   SEED {session.Settings.Seed}   /   32 x 32", body, muted, 32, 61);
        g.DrawImageUnscaled(map, 32, 102);
        var a = session.Result.Assessment!;
        string pathText = a.HasPath ? a.ShortestPath.ToString() : "NONE";
        g.DrawString($"LOCAL PASS   |   ALL CONNECTED {(a.AllWalkableReachable ? "YES" : "NO")}   |   PATH {pathText}   |   REACHABLE {a.ReachableCells} / {a.WalkableCells}", body, Brushes.White, 32, map.Height + 118);
        g.DrawString($"WOOD: ROOM + CORRIDOR  /  GRAY: WALL  /  E: ENTRANCE  /  X: EXIT  /  ROOMS {session.Rooms.Count}  /  ATTEMPTS {session.Result.Attempts.Count}", body, muted, 32, map.Height + 151);
        image.Save(path, ImageFormat.Png);
    }
    public void Dispose() => sheet.Dispose();
}
