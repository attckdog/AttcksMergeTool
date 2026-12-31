using System.Drawing.Drawing2D;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// Draws a scene's axes one row each: a speed heatmap along the top of the row, the stroke
/// waveform beneath it coloured by speed, and the axis's action count and speeds at the right.
/// Hovering shows the time and position under the pointer.
/// </summary>
public sealed class ScriptWaveformView : Control
{
    private const int LabelWidth = 72;
    /// <summary>
    /// Short enough that six axes fit in a modest panel; the stats still fit at this height,
    /// and the axis label shrinks to suit.
    /// </summary>
    private const int MinRowHeight = 44;
    private const int MaxRowHeight = 140;
    private const int RowGap = 2;

    /// <summary>Speed (units/sec) to colour. Idle is grey, slow teal and green, fast yellow to red.</summary>
    private static readonly (double Speed, Color Colour)[] HeatStops = [
        (0, Color.FromArgb(70, 70, 70)),
        (30, Color.FromArgb(30, 130, 140)),
        (100, Color.FromArgb(30, 190, 140)),
        (180, Color.FromArgb(40, 200, 50)),
        (280, Color.FromArgb(210, 200, 30)),
        (380, Color.FromArgb(230, 130, 30)),
        (520, Color.FromArgb(215, 30, 30))
    ];

    /// <summary>How many distinct colours the waveform pens are quantised to.</summary>
    private const int PenSteps = 64;
    private const double PenMaxSpeed = 600;

    /// <summary>The axis label font, sized to the rows each time they are drawn.</summary>
    private Font _axisFont = new("Consolas", 22F, FontStyle.Bold);
    private readonly Font _titleFont = new("Segoe UI", 10.5F, FontStyle.Bold);
    private readonly Font _statCaptionFont = new("Segoe UI", 7F, FontStyle.Bold);
    private readonly Font _statValueFont = new("Segoe UI", 11F, FontStyle.Bold);
    private readonly Font _messageFont = new("Segoe UI", 11F);
    private readonly Pen[] _wavePens = new Pen[PenSteps + 1];

    private ScriptOverview? _overview;
    private string _emptyMessage = "Open a funscript to see its axes.";
    private Point? _hover;

    public ScriptWaveformView() {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        for (int i = 0; i <= PenSteps; i++) {
            _wavePens[i] = new Pen(Brighten(HeatColour(i * PenMaxSpeed / PenSteps), 0.25F), 1.2F);
        }
    }

    /// <summary>The scene on show, or null for the empty message.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ScriptOverview? Overview {
        get => _overview;
        set {
            _overview = value;
            Redraw();
        }
    }

    /// <summary>
    /// Whether the first row gives the timeline's length. Off where the script's own length is
    /// shown beside the view, as the timeline may be stretched to the video's.
    /// </summary>
    [System.ComponentModel.DefaultValue(true)]
    public bool ShowDuration { get; init; } = true;

    /// <summary>What is shown in place of the rows when there is nothing to draw.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string EmptyMessage {
        get => _emptyMessage;
        set {
            _emptyMessage = value;
            Redraw();
        }
    }

    /// <summary>
    /// The height that fits every row at a comfortable size, for a host that wants to size
    /// itself to the content.
    /// </summary>
    public int PreferredContentHeight(int rowHeight = 76) =>
        _overview is { Tracks.Count: > 0 } overview ? overview.Tracks.Count * (rowHeight + RowGap) : 200;

    /// <summary>Colour for <paramref name="speed"/> units per second, blended between the stops.</summary>
    public static Color HeatColour(double speed) {
        if (double.IsNaN(speed) || speed <= HeatStops[0].Speed) return HeatStops[0].Colour;

        for (int i = 1; i < HeatStops.Length; i++) {
            if (speed > HeatStops[i].Speed) continue;

            (double lowSpeed, Color low) = HeatStops[i - 1];
            (double highSpeed, Color high) = HeatStops[i];

            return Blend(low, high, (float)((speed - lowSpeed) / (highSpeed - lowSpeed)));
        }

        return HeatStops[^1].Colour;
    }

    // --- Painting ---

    /// <summary>
    /// The rows as last drawn. Rebuilt only when the scene or the size changes, so hovering -
    /// which repaints on every mouse move - costs a blit and a line rather than every keyframe.
    /// </summary>
    private Bitmap? _rendered;

    protected override void OnPaint(PaintEventArgs e) {
        if (_rendered is null || _rendered.Size != ClientSize) {
            _rendered?.Dispose();
            _rendered = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height));

            using Graphics canvas = Graphics.FromImage(_rendered);
            Render(canvas);
        }

        e.Graphics.DrawImageUnscaled(_rendered, 0, 0);

        if (_overview is { Tracks.Count: > 0 } overview && overview.DurationMs > 0) {
            DrawPlayhead(e.Graphics, overview, RowHeight(overview));
            DrawHover(e.Graphics, overview, RowHeight(overview));
        }
    }

    /// <summary>The media time to mark with a playhead, or null for none.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double? PlayheadMs {
        get => _playheadMs;
        set {
            if (_playheadMs == value) return;

            _playheadMs = value;
            Invalidate();
        }
    }

    private double? _playheadMs;

    /// <summary>Raised with the time under the pointer when the rows are clicked.</summary>
    public event Action<int>? TimeClicked;

    private void DrawPlayhead(Graphics g, ScriptOverview overview, int rowHeight) {
        if (_playheadMs is not { } ms) return;

        Rectangle plot = PlotArea(new Rectangle(0, 0, ClientSize.Width, rowHeight));
        float x = plot.Left + (float)(Math.Clamp(ms / overview.DurationMs, 0, 1) * plot.Width);
        int bottom = (overview.Tracks.Count * (rowHeight + RowGap)) - RowGap;

        using var pen = new Pen(Color.FromArgb(255, 80, 200, 255), 2F);
        g.DrawLine(pen, x, 0, x, bottom);
    }

    private void Render(Graphics g) {
        g.Clear(BackColor);

        if (_overview is not { Tracks.Count: > 0 } overview || overview.DurationMs <= 0) {
            TextRenderer.DrawText(g, _emptyMessage, _messageFont, ClientRectangle, Theme.MutedText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        int rowHeight = RowHeight(overview);

        // Points from pixels: about two thirds of the row, no bigger than the 22pt it was designed at.
        float points = Math.Clamp(rowHeight * 0.6F * 72F / g.DpiY, 8F, 22F);

        if (Math.Abs(_axisFont.SizeInPoints - points) > 0.1F) {
            _axisFont.Dispose();
            _axisFont = new Font("Consolas", points, FontStyle.Bold);
        }

        for (int i = 0; i < overview.Tracks.Count; i++) {
            var row = new Rectangle(0, i * (rowHeight + RowGap), ClientSize.Width, rowHeight);

            DrawRow(g, overview, overview.Tracks[i], row, first: i == 0);
        }

        DrawMarks(g, overview, rowHeight);
    }

    /// <summary>A line down the rows where each chapter or bookmark starts. Hovering names it.</summary>
    private void DrawMarks(Graphics g, ScriptOverview overview, int rowHeight) {
        Rectangle plot = PlotArea(new Rectangle(0, 0, ClientSize.Width, rowHeight));
        int bottom = (overview.Tracks.Count * (rowHeight + RowGap)) - RowGap;

        using var chapter = new Pen(Color.FromArgb(190, Color.White), 1F);
        using var bookmark = new Pen(Color.FromArgb(190, Color.White), 1F) { DashStyle = DashStyle.Dash };

        foreach (SceneMark mark in overview.Marks) {
            if (mark.StartMs <= 0 || mark.StartMs >= overview.DurationMs) continue;

            float x = plot.Left + (float)((double)mark.StartMs / overview.DurationMs * plot.Width);
            g.DrawLine(mark.IsBookmark ? bookmark : chapter, x, 0, x, bottom);
        }
    }

    private int RowHeight(ScriptOverview overview) =>
        Math.Clamp((ClientSize.Height / overview.Tracks.Count) - RowGap, MinRowHeight, MaxRowHeight);

    private Rectangle PlotArea(Rectangle row) =>
        new(row.Left + LabelWidth, row.Top, Math.Max(1, row.Width - LabelWidth), row.Height);

    private void DrawRow(Graphics g, ScriptOverview overview, AxisTrack track, Rectangle row, bool first) {
        // The label: the axis code on the colour of its average speed.
        var label = new Rectangle(row.Left, row.Top, LabelWidth, row.Height);
        using (var labelFill = new SolidBrush(HeatColour(track.AverageSpeed))) g.FillRectangle(labelFill, label);
        DrawOutlined(g, track.Axis, _axisFont, label, Color.Black, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

        Rectangle plot = PlotArea(row);
        int heatHeight = (int)(plot.Height * 0.4);
        var heat = new Rectangle(plot.Left, plot.Top, plot.Width, heatHeight);
        var wave = new Rectangle(plot.Left, plot.Top + heatHeight, plot.Width, plot.Height - heatHeight);

        // One bucket every few pixels, blended into its neighbours so the band reads smoothly.
        int bucketCount = Math.Max(1, plot.Width / 4);
        double[] speeds = ScriptAnalysis.SpeedBuckets(track.Actions, overview.DurationMs, bucketCount);
        float bucketWidth = (float)plot.Width / bucketCount;

        for (int b = 0; b < bucketCount; b++) {
            Color left = HeatColour(speeds[b]);
            Color right = HeatColour(b + 1 < bucketCount ? speeds[b + 1] : speeds[b]);
            var cell = new RectangleF(plot.Left + (b * bucketWidth), plot.Top, bucketWidth + 1, plot.Height);

            using var brush = new LinearGradientBrush(
                new PointF(cell.Left, 0), new PointF(cell.Right + 0.01F, 0), left, right);

            g.FillRectangle(brush, cell.Left, heat.Top, cell.Width, heat.Height);

            // The waveform's backdrop is the same heat, dimmed, so the line stays readable.
            using var dim = new LinearGradientBrush(
                new PointF(cell.Left, 0), new PointF(cell.Right + 0.01F, 0), Darken(left, 0.75F), Darken(right, 0.75F));

            g.FillRectangle(dim, cell.Left, wave.Top, cell.Width, wave.Height);
        }

        DrawWave(g, overview, track, Rectangle.Inflate(wave, 0, -3));

        // Title, top left of the first row.
        if (first) {
            var title = new Rectangle(plot.Left + 6, plot.Top + 1, plot.Width - 330, heatHeight);
            DrawOutlined(g, overview.Title, _titleFont, title, Color.Black, Color.White,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
        }

        // Stats, top right.
        int x = plot.Right - 6;
        x = DrawStat(g, "Avg Speed", $"{track.AverageSpeed:0}", x, plot.Top);
        x = DrawStat(g, "Max Speed", $"{track.MaxSpeed:0}", x, plot.Top);
        x = DrawStat(g, "Actions", $"{track.ActionCount:N0}", x, plot.Top);
        if (first && ShowDuration) DrawStat(g, "Duration", FormatTime(overview.DurationMs, withMs: false), x, plot.Top);
    }

    private void DrawWave(Graphics g, ScriptOverview overview, AxisTrack track, Rectangle area) {
        IReadOnlyList<ActionPoint> actions = track.Actions;
        if (actions.Count == 0) return;

        double scale = (double)area.Width / overview.DurationMs;
        float X(int at) => (float)(area.Left + (at * scale));
        float Y(int pos) => area.Bottom - (Math.Clamp(pos, 0, 100) / 100F * area.Height);

        SmoothingMode previous = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (actions.Count == 1) {
            g.DrawLine(_wavePens[0], area.Left, Y(actions[0].Pos), area.Right, Y(actions[0].Pos));
        }

        for (int i = 1; i < actions.Count; i++) {
            double speed = ScriptAnalysis.SegmentSpeed(actions[i - 1], actions[i]);
            int step = (int)Math.Clamp(speed / PenMaxSpeed * PenSteps, 0, PenSteps);

            g.DrawLine(_wavePens[step], X(actions[i - 1].At), Y(actions[i - 1].Pos), X(actions[i].At), Y(actions[i].Pos));
        }

        g.SmoothingMode = previous;
    }

    /// <summary>Draws one caption-over-value stat ending at <paramref name="right"/>, and returns where the next should end.</summary>
    private int DrawStat(Graphics g, string caption, string value, int right, int top) {
        // Measured, not fixed: the fonts scale with the display, and a fixed box clips them.
        Size captionSize = TextRenderer.MeasureText(g, caption, _statCaptionFont, Size.Empty, TextFormatFlags.NoPadding);
        Size valueSize = TextRenderer.MeasureText(g, value, _statValueFont, Size.Empty, TextFormatFlags.NoPadding);
        int width = Math.Max(captionSize.Width, valueSize.Width) + 2;

        var captionBox = new Rectangle(right - width, top + 1, width, captionSize.Height + 2);
        var valueBox = new Rectangle(right - width, top + captionSize.Height - 1, width, valueSize.Height + 2);

        DrawOutlined(g, caption, _statCaptionFont, captionBox, Color.Black, Color.White, TextFormatFlags.Right);
        DrawOutlined(g, value, _statValueFont, valueBox, Color.Black, Color.White, TextFormatFlags.Right);

        return right - width - 12;
    }

    private void DrawHover(Graphics g, ScriptOverview overview, int rowHeight) {
        if (_hover is not { } point) return;

        Rectangle plot = PlotArea(new Rectangle(0, 0, ClientSize.Width, rowHeight));
        if (point.X < plot.Left || point.X > plot.Right) return;

        int at = (int)((point.X - plot.Left) / (double)plot.Width * overview.DurationMs);
        int rows = overview.Tracks.Count;
        int bottom = (rows * (rowHeight + RowGap)) - RowGap;

        using (var cursor = new Pen(Color.FromArgb(200, Color.White))) g.DrawLine(cursor, point.X, 0, point.X, bottom);

        int rowIndex = point.Y / (rowHeight + RowGap);
        string text = FormatTime(at, withMs: true);

        // With the button held, the pointer can be dragged off the top as well as the bottom.
        if (point.Y >= 0 && rowIndex < rows && ScriptAnalysis.PositionAt(overview.Tracks[rowIndex].Actions, at) is { } pos) {
            text += $"  ·  {overview.Tracks[rowIndex].Axis} {pos}";
        }

        // The width of a line is how close the pointer can be brought to it.
        int nearMs = (int)Math.Min(int.MaxValue / 2, 2.0 / plot.Width * overview.DurationMs);
        if (SceneMarks.At(overview.Marks, (long)at + nearMs) is >= 0 and int mark) text += $"  \u00B7  {overview.Marks[mark].Name}";

        Size size = TextRenderer.MeasureText(text, _messageFont, Size.Empty, TextFormatFlags.NoPrefix);
        int x = point.X + 10 + size.Width > ClientSize.Width ? Math.Max(0, point.X - 10 - size.Width) : point.X + 10;
        var box = new Rectangle(x, Math.Max(0, point.Y - size.Height - 6), size.Width + 4, size.Height + 2);

        using (var fill = new SolidBrush(Color.FromArgb(220, 20, 20, 20))) g.FillRectangle(fill, box);
        TextRenderer.DrawText(g, text, _messageFont, box, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    private static string FormatTime(int ms, bool withMs) {
        var time = TimeSpan.FromMilliseconds(ms);
        string whole = time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{(int)time.TotalMinutes}:{time:ss}";

        return withMs ? $"{whole}.{time.Milliseconds:000}" : whole;
    }

    /// <summary>Text with a one-pixel outline, so it reads on any heat colour.</summary>
    private static void DrawOutlined(Graphics g, string text, Font font, Rectangle box, Color outline, Color fill, TextFormatFlags flags) {
        flags |= TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

        foreach ((int dx, int dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1), (1, 1) }) {
            TextRenderer.DrawText(g, text, font, new Rectangle(box.X + dx, box.Y + dy, box.Width, box.Height), outline, flags);
        }

        TextRenderer.DrawText(g, text, font, box, fill, flags);
    }

    private static Color Blend(Color a, Color b, float t) {
        t = Math.Clamp(t, 0F, 1F);
        return Color.FromArgb(
            (int)(a.R + ((b.R - a.R) * t)),
            (int)(a.G + ((b.G - a.G) * t)),
            (int)(a.B + ((b.B - a.B) * t)));
    }

    private static Color Darken(Color colour, float amount) => Blend(colour, Color.FromArgb(18, 18, 18), amount);

    private static Color Brighten(Color colour, float amount) => Blend(colour, Color.White, amount);

    /// <summary>Throws away the cached rows so the next paint draws them afresh.</summary>
    private void Redraw() {
        _rendered?.Dispose();
        _rendered = null;
        Invalidate();
    }

    // --- Hover ---

    protected override void OnMouseClick(MouseEventArgs e) {
        base.OnMouseClick(e);

        if (e.Button != MouseButtons.Left || _overview is not { DurationMs: > 0 } overview) return;

        Rectangle plot = PlotArea(new Rectangle(0, 0, ClientSize.Width, 1));
        if (e.X < plot.Left || e.X > plot.Right) return;

        TimeClicked?.Invoke((int)((e.X - plot.Left) / (double)plot.Width * overview.DurationMs));
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        _hover = e.Location;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        _hover = null;
        Invalidate();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _axisFont.Dispose();
            _titleFont.Dispose();
            _statCaptionFont.Dispose();
            _statValueFont.Dispose();
            _messageFont.Dispose();
            foreach (Pen pen in _wavePens) pen.Dispose();
            _rendered?.Dispose();
        }

        base.Dispose(disposing);
    }
}
