using System.Drawing.Drawing2D;
using System.Security.Cryptography;
using SealedGod.Wfc;
using SealedGod.Wfc.Generation;

namespace SealedGod.Viewer;

internal sealed class MainForm : Form
{
    private readonly NumericUpDown seed = new() { Minimum = 0, Maximum = uint.MaxValue, Value = 4480, Height = 32, ThousandsSeparator = false };
    private readonly NumericUpDown budget = new() { Minimum = 1, Maximum = 50, Value = 50, Height = 32 };
    private readonly ComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Height = 32 };
    private readonly CheckBox hazards = new() { Text = "Lava and void", Height = 28 };
    private readonly CheckBox grid = new() { Text = "Grid", Height = 28 };
    private readonly CheckBox path = new() { Text = "Path", Height = 28 };
    private readonly CheckBox rooms = new() { Text = "Rooms", Height = 28 };
    private readonly Button generate = new() { Text = "Generate", Height = 36 };
    private readonly Button random = new() { Text = "Random", Height = 36 };
    private readonly Button savePng = new() { Text = "Save PNG", Height = 32, Enabled = false };
    private readonly Button saveJson = new() { Text = "Save JSON", Height = 32, Enabled = false };
    private readonly Button advancedToggle = new() { Text = "Advanced +", Height = 30, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label metrics = new() { Text = "Ready", Height = 100 };
    private readonly Label inspection = new() { Text = "Hover over a tile to inspect it.", Height = 72 };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(20, 5, 0, 0), Text = "Ready" };
    private readonly MapCanvas canvas = new() { Dock = DockStyle.Fill };
    private readonly TextBox attempts = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 100, WordWrap = true };
    private readonly FlowLayoutPanel advanced = new() { FlowDirection = FlowDirection.TopDown, WrapContents = false,
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Visible = false, Margin = Padding.Empty };
    private readonly MapRenderer renderer = new();
    private MapSession? session;
    private CancellationTokenSource? cancellation;
    private static readonly Color Background = Color.FromArgb(17, 23, 33), PanelColor = Color.FromArgb(25, 33, 46), Muted = Color.FromArgb(160, 177, 199);

    public MainForm()
    {
        Text = "Dungeon Generator — Tower of the Sealed God";
        Size = new Size(1140, 840); MinimumSize = new Size(960, 700);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10f); BackColor = Background; ForeColor = Color.FromArgb(230, 238, 249);
        AutoScaleMode = AutoScaleMode.Dpi;
        var header = new Panel { Dock = DockStyle.Top, Height = 72, Padding = new Padding(22, 10, 22, 8), BackColor = PanelColor };
        header.Controls.Add(new Label { Text = "Tower of the Sealed God", Dock = DockStyle.Bottom, Height = 22, ForeColor = Muted });
        header.Controls.Add(new Label { Text = "Dungeon Generator", Dock = DockStyle.Top, Height = 30, Font = new Font("Segoe UI", 17, FontStyle.Bold) });
        var side = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 280, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, AutoScroll = true, Padding = new Padding(16, 20, 12, 16), BackColor = PanelColor };
        mode.Items.AddRange(new object[] { "Room connected", "Local (research)", "Validated (research)" });
        mode.DropDownWidth = 245; mode.SelectedIndex = 0;
        AddLabel("Seed", 24); Add(seed);
        AddRow(40, generate, random);
        AddLabel("View", 28, true); AddRow(32, grid, path, rooms);
        AddRow(38, savePng, saveJson);
        AddLabel("Map", 28, true); Add(metrics);
        Add(advancedToggle);
        AddLabel("Mode", 23, parent: advanced); Add(mode, advanced);
        AddLabel("Attempt limit", 23, parent: advanced); Add(budget, advanced); Add(hazards, advanced);
        AddLabel("Attempt log", 26, true, advanced); Add(attempts, advanced); Add(inspection, advanced);
        AddLabel("Research modes may accept maps with disconnected rooms or unused corridors.", 52, parent: advanced);
        side.Controls.Add(advanced);
        Controls.Add(canvas); Controls.Add(side); Controls.Add(header); Controls.Add(status);
        foreach (Button b in new[] { generate, random, savePng, saveJson, advancedToggle })
        {
            b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Color.FromArgb(63, 82, 109);
            b.BackColor = b == generate ? Color.FromArgb(39, 107, 142) : Color.FromArgb(36, 49, 67);
            b.ForeColor = ForeColor; b.Cursor = Cursors.Hand;
        }
        attempts.BackColor = Background; attempts.ForeColor = Muted; attempts.BorderStyle = BorderStyle.FixedSingle;
        inspection.ForeColor = Muted; status.ForeColor = Muted;
        advancedToggle.FlatAppearance.BorderSize = 0;
        advancedToggle.Click += (_, _) => { advanced.Visible = !advanced.Visible; advancedToggle.Text = advanced.Visible ? "Advanced −" : "Advanced +"; };
        generate.Click += async (_, _) =>
        {
            if (cancellation == null) await Generate();
            else { cancellation.Cancel(); status.Text = "Cancelling…"; }
        };
        random.Click += async (_, _) => { seed.Value = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)); await Generate(); };
        foreach (var toggle in new[] { grid, path, rooms }) toggle.CheckedChanged += (_, _) => RefreshMap();
        savePng.Click += (_, _) => Save(true);
        saveJson.Click += (_, _) => Save(false);
        canvas.CellHovered += Inspect;
        Shown += async (_, _) => await Generate();
        FormClosing += (_, _) => cancellation?.Cancel();

        void Add(Control control, Control? parent = null) { control.Width = 236; control.Margin = new Padding(0, 0, 0, 6); (parent ?? side).Controls.Add(control); }
        void AddLabel(string text, int height, bool bold = false, Control? parent = null) => Add(new Label { Text = text, Height = height,
            ForeColor = bold ? ForeColor : Muted, Font = bold ? new Font(Font, FontStyle.Bold) : Font }, parent);
        void AddRow(int height, params Control[] controls)
        {
            var row = new TableLayoutPanel { Height = height, ColumnCount = controls.Length, RowCount = 1, Margin = Padding.Empty };
            for (int i = 0; i < controls.Length; i++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / controls.Length));
                controls[i].Dock = DockStyle.Fill; controls[i].Margin = new Padding(0, 0, i == controls.Length - 1 ? 0 : 6, 0);
                row.Controls.Add(controls[i], i, 0);
            }
            Add(row);
        }
    }

    private async Task Generate()
    {
        if (cancellation != null) return;
        uint requestedSeed = (uint)seed.Value;
        int maxAttempts = (int)budget.Value;
        bool includeHazards = hazards.Checked;
        var requestedMode = mode.SelectedIndex switch { 0 => GenerationMode.RoomConnected, 1 => GenerationMode.Local, _ => GenerationMode.Validated };
        cancellation = new CancellationTokenSource();
        SetBusy(true); session = null; canvas.SetMap(null); canvas.EmptyMessage = "Generating map…"; attempts.Clear(); metrics.Text = "Generating…";
        inspection.Text = "Hover over a tile to inspect it.";
        status.Text = $"Seed {requestedSeed} · Attempt 1 / {maxAttempts}";
        int count = 0;
        var progress = new Progress<CourseAttempt>(a =>
        {
            if (IsDisposed) return;
            count++;
            string state = !a.Wfc.Success ? "Contradiction" : a.Accepted ? "Accepted" :
                a.CorridorAssessment?.AllCorridorsConnectDifferentRooms == false ? $"{a.CorridorAssessment.NonConnectingCorridorCells} unused corridor cells" : "Connectivity check failed";
            attempts.AppendText($"#{count}  Seed {a.Wfc.Seed}\r\n{state}\r\n");
            status.Text = $"Generating · Attempt {count} / {maxAttempts}";
        });
        try
        {
            var token = cancellation.Token;
            var generated = await Task.Run(() => MapSession.Generate(requestedSeed, requestedMode, includeHazards, maxAttempts,
                token, a => ((IProgress<CourseAttempt>)progress).Report(a)), token);
            if (IsDisposed) return;
            session = generated;
            if (!session.Result.Success)
            {
                metrics.Text = $"No valid map after {maxAttempts} attempts.\nTry a different seed.";
                canvas.EmptyMessage = "No valid map. Try another seed.";
                status.Text = "Generation failed · Save JSON for details.";
                attempts.AppendText(session.Result.FailureReason + "\r\n");
                return;
            }
            var a = session.Result.Assessment!;
            metrics.Text = $"{session.Rooms.Count} rooms · {(a.HasPath ? a.ShortestPath + " steps" : "No exit path")}\n" +
                $"Reachable: {a.ReachableCells} / {a.WalkableCells}\n" +
                $"Corridor links: {(session.Corridors!.AllCorridorsConnectDifferentRooms ? "valid" : session.Corridors.NonConnectingCorridorCells + " unused cells")}\n" +
                $"{session.Result.Attempts.Count} attempts · {session.Result.ElapsedMilliseconds / 1000:F2} s";
            inspection.Text = "Hover over a tile to inspect it.";
            RefreshMap(); status.Text = requestedMode == GenerationMode.RoomConnected ? "All rooms connected · 32 × 32" : $"{requestedMode} research map · 32 × 32";
        }
        catch (OperationCanceledException) { if (!IsDisposed) { metrics.Text = "Cancelled"; status.Text = "Generation cancelled"; canvas.EmptyMessage = "Generation cancelled"; } }
        catch (Exception ex) { if (!IsDisposed) { metrics.Text = "Generation failed"; status.Text = "Generation failed · See error details."; canvas.EmptyMessage = "Generation failed"; MessageBox.Show(this, ex.Message, "Generation error"); } }
        finally
        {
            cancellation.Dispose(); cancellation = null;
            if (!IsDisposed) SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        foreach (Control control in new Control[] { seed, budget, mode, hazards, random }) control.Enabled = !busy;
        generate.Text = busy ? "Cancel" : "Generate";
        savePng.Enabled = !busy && session?.Result.Success == true; saveJson.Enabled = !busy && session != null;
    }
    private void RefreshMap()
    {
        if (session?.Result.Success == true) canvas.SetMap(renderer.Render(session, grid.Checked, path.Checked, rooms.Checked));
    }
    private void Inspect(int x, int y)
    {
        if (session?.Result.Map == null) return;
        var tile = session.Result.Map[x, y]; int i = session.Model.Registry.IndexOf(tile.Id);
        string openings = string.Concat(Enum.GetValues<Direction>().Where(tile.IsOpen).Select(d => "NESW"[(int)d]));
        inspection.Text = $"({x}, {y})  {tile.Id}\n{session.Model.Module(i)} · {(tile.Walkable ? "Walkable" : "Blocked")}\nOpenings: {(openings.Length == 0 ? "None" : openings)}";
    }
    private void Save(bool png)
    {
        if (session == null) return;
        using var dialog = new SaveFileDialog { Title = png ? "Save map image" : "Save map data",
            Filter = png ? "PNG image|*.png" : "JSON map|*.json", AddExtension = true,
            FileName = $"wfc-{session.Result.Mode.ToString().ToLowerInvariant()}-{session.Settings.Seed}.{(png ? "png" : "json")}", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            if (png) renderer.SavePoster(session, dialog.FileName, grid.Checked, path.Checked, rooms.Checked);
            else session.SaveJson(dialog.FileName, grid.Checked, path.Checked, rooms.Checked);
            status.Text = "Saved " + System.IO.Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export failed"); }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { renderer.Dispose(); canvas.SetMap(null); }
        base.Dispose(disposing);
    }
}

internal sealed class MapCanvas : Control
{
    private string emptyMessage = "Preparing map…";
    public string EmptyMessage { get => emptyMessage; set { emptyMessage = value; Invalidate(); } }
    private Bitmap? bitmap;
    private Rectangle bounds;
    private Point previous = new(-1, -1);
    public event Action<int, int>? CellHovered;
    public MapCanvas() { DoubleBuffered = true; BackColor = Color.FromArgb(13, 19, 28); ResizeRedraw = true; }
    public void SetMap(Bitmap? image) { bitmap?.Dispose(); bitmap = image; previous = new Point(-1, -1); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (bitmap == null)
        {
            TextRenderer.DrawText(e.Graphics, emptyMessage, Font, ClientRectangle, Color.FromArgb(160, 177, 199), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        int size = Math.Max(1, Math.Min(Width - 48, Height - 48));
        bounds = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
        e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        e.Graphics.DrawImage(bitmap, bounds);
        using var border = new Pen(Color.FromArgb(63, 82, 109)); e.Graphics.DrawRectangle(border, bounds);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (bitmap == null || !bounds.Contains(e.Location)) return;
        var cell = new Point((e.X - bounds.X) * 32 / bounds.Width, (e.Y - bounds.Y) * 32 / bounds.Height);
        if (cell == previous) return; previous = cell; CellHovered?.Invoke(cell.X, cell.Y);
    }
}
