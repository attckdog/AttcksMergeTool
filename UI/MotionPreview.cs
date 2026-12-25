using System.Drawing.Drawing2D;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// Draws what a motion generator does over <see cref="SpanMs"/>. Given <see cref="Points"/>, the
/// span is one cycle and the points can be edited: drag one to move it, click empty space to
/// add one, right-click one to remove it.
/// </summary>
public sealed class MotionPreview : Control
{
    private const int Pad = 10;
    private const int Grab = 8;

    private MotionGenerator? _generator;
    private CurvePoint? _dragging;

    public MotionPreview() {
        DoubleBuffered = true;
        BackColor = Theme.Well;
        ForeColor = Theme.Text;
        Cursor = Cursors.Default;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public MotionGenerator? Generator {
        get => _generator;
        set {
            _generator = value;
            Invalidate();
        }
    }

    /// <summary>How much motion time the width shows.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double SpanMs { get; set; } = 6000;

    /// <summary>The curve being edited, or null when there is nothing to edit.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public List<CurvePoint>? Points { get; set; }

    /// <summary>What is shown when there is no generator.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string EmptyMessage { get; set; } = string.Empty;

    /// <summary>Raised as the points change, so the owner can rebuild the generator.</summary>
    public event EventHandler? PointsChanged;

    private RectangleF Plot => new(Pad, Pad, Math.Max(1, Width - (2 * Pad)), Math.Max(1, Height - (2 * Pad)));

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        RectangleF plot = Plot;

        using (var grid = new Pen(Color.FromArgb(60, 60, 60))) {
            foreach (float y in new[] { 0f, 0.5f, 1f }) g.DrawLine(grid, plot.Left, plot.Top + (y * plot.Height), plot.Right, plot.Top + (y * plot.Height));
        }

        if (_generator is null) {
            TextRenderer.DrawText(g, EmptyMessage, Font, Rectangle.Round(plot), Theme.MutedText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        int samples = Math.Max(2, (int)plot.Width);
        var line = new PointF[samples];

        for (int i = 0; i < samples; i++) {
            double ms = SpanMs * i / (samples - 1);
            line[i] = new PointF(plot.Left + i, YOf(_generator.ValueAt(ms), plot));
        }

        using (var pen = new Pen(Theme.Link, 2f)) g.DrawLines(pen, line);

        if (Points is null) return;

        using var fill = new SolidBrush(Color.White);
        using var edge = new Pen(Theme.Link, 2f);

        foreach (CurvePoint point in Points) {
            PointF at = ScreenOf(point, plot);
            g.FillEllipse(fill, at.X - 5, at.Y - 5, 10, 10);
            g.DrawEllipse(edge, at.X - 5, at.Y - 5, 10, 10);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if (Points is null) return;

        CurvePoint? hit = HitTest(e.Location);

        if (e.Button == MouseButtons.Right) {
            if (hit is not null && Points.Count > 1) {
                Points.Remove(hit);
                Changed();
            }

            return;
        }

        if (e.Button != MouseButtons.Left) return;

        if (hit is null) {
            hit = new CurvePoint();
            Points.Add(hit);
        }

        _dragging = hit;
        Capture = true;
        MoveTo(hit, e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (Points is null) return;

        if (_dragging is { } point) {
            MoveTo(point, e.Location);
            return;
        }

        Cursor = HitTest(e.Location) is null ? Cursors.Cross : Cursors.Hand;
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        _dragging = null;
        Capture = false;
    }

    private void MoveTo(CurvePoint point, Point location) {
        RectangleF plot = Plot;
        point.T = Math.Clamp((location.X - plot.Left) / plot.Width, 0, 0.999);
        point.Pos = (int)Math.Round(Math.Clamp(100 - ((location.Y - plot.Top) / plot.Height * 100), 0, 100));

        Points!.Sort((a, b) => a.T.CompareTo(b.T));
        Changed();
    }

    private void Changed() {
        PointsChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    private CurvePoint? HitTest(Point location) {
        RectangleF plot = Plot;

        return Points?.Select(point => (point, at: ScreenOf(point, plot)))
            .Where(pair => Math.Abs(pair.at.X - location.X) <= Grab && Math.Abs(pair.at.Y - location.Y) <= Grab)
            .Select(pair => pair.point)
            .FirstOrDefault();
    }

    private static PointF ScreenOf(CurvePoint point, RectangleF plot) =>
        new(plot.Left + (float)(point.T * plot.Width), YOf(point.Pos, plot));

    private static float YOf(double position, RectangleF plot) => plot.Top + (float)((100 - position) / 100 * plot.Height);
}
