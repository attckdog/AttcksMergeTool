using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace AttcksMergeTool.UI;

/// <summary>
/// An axis's limits on one track, with a bar for each: the lit part between them is the travel
/// it may use. While previewing, a marker under the track moves the device between the bars.
/// </summary>
/// <remarks>
/// Click a bar and drag it, or use the arrow keys, with Page Up and Page Down for bigger steps.
/// Tab goes from one bar to the next before leaving the control.
/// </remarks>
public sealed class AxisLimitSlider : Control
{
    private enum Part { Min, Max, Marker }

    private const int Side = 14;
    private const int BarHeight = 18;
    private const int BarWidth = 6;

    // Below the two values, however tall the system text size makes them.
    private int TrackY => Font.Height + (BarHeight / 2);
    private int MarkerY => TrackY + 17;

    private int _min;
    private int _max = 100;
    private double _marker = 50;
    private bool _previewing;
    private bool _dragging;
    private Part _active = Part.Min;

    public AxisLimitSlider() {
        SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        TabStop = true;
        Size = new Size(250, TrackY + 26);
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        AccessibleRole = AccessibleRole.Slider;
    }

    /// <summary>Raised as the marker moves, by hand or carried along by a limit.</summary>
    public event EventHandler? MarkerMoved;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Min => _min;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Max => _max;

    /// <summary>Where the marker is, in percent of the axis's travel; always between the limits.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Marker => _marker;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Previewing => _previewing;

    public void SetLimits(int min, int max) {
        _min = Math.Clamp(Math.Min(min, max), 0, 100);
        _max = Math.Clamp(Math.Max(min, max), 0, 100);
        _marker = Math.Clamp(_marker, _min, _max);
        Changed();
    }

    /// <summary>Shows the marker, starting as near <paramref name="position"/> as the limits allow.</summary>
    public void StartPreview(double position) {
        _previewing = true;
        _active = Part.Marker;
        _marker = Math.Clamp(position, _min, _max);
        Changed();
    }

    public void StopPreview() {
        _previewing = false;
        if (_active == Part.Marker) {
            _active = Part.Min;
            _dragging = false;
        }

        Changed();
    }

    private float XOf(double value) => Side + (float)(value / 100 * (Width - (2 * Side)));

    private double ValueAt(int x) => Math.Clamp((x - Side) * 100.0 / Math.Max(1, Width - (2 * Side)), 0, 100);

    private void MoveTo(Part handle, double value) {
        double marker = _marker;

        switch (handle) {
            case Part.Min:
                _min = (int)Math.Round(Math.Clamp(value, 0, _max));
                marker = _min;
                break;
            case Part.Max:
                _max = (int)Math.Round(Math.Clamp(value, _min, 100));
                marker = _max;
                break;
            default:
                marker = Math.Clamp(value, _min, _max);
                break;
        }

        // A limit takes the marker with it, so the device shows where the limit now is.
        bool moved = _previewing && Math.Abs(marker - _marker) > 0.001;
        if (_previewing) _marker = marker;

        Changed();
        if (moved) MarkerMoved?.Invoke(this, EventArgs.Empty);
    }

    private void Changed() {
        AccessibleDescription = _previewing ? $"{_min} to {_max}, at {_marker:0}" : $"{_min} to {_max}";
        Invalidate();
    }

    private Part PartAt(Point location) {
        if (_previewing && location.Y > TrackY + (BarHeight / 2)) return Part.Marker;

        double value = ValueAt(location.X);

        // With both bars in one place, the one that has room to move that way.
        if (_min == _max) return value > _max || _max == 0 ? Part.Max : Part.Min;

        return Math.Abs(value - _min) <= Math.Abs(value - _max) ? Part.Min : Part.Max;
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        Focus();
        _active = PartAt(e.Location);
        _dragging = true;
        Capture = true;
        MoveTo(_active, ValueAt(e.X));
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (_dragging) MoveTo(_active, ValueAt(e.X));
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        _dragging = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if (!Capture) _dragging = false;
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);

        int step = e.KeyCode switch {
            Keys.Left or Keys.Down => -1,
            Keys.Right or Keys.Up => 1,
            Keys.PageDown => -10,
            Keys.PageUp => 10,
            _ => 0
        };

        if (step == 0) return;

        e.Handled = true;
        MoveTo(_active, step + _active switch { Part.Min => _min, Part.Max => _max, _ => _marker });
    }

    protected override bool ProcessDialogKey(Keys keyData) {
        if ((keyData & Keys.KeyCode) == Keys.Tab && (keyData & (Keys.Control | Keys.Alt)) == 0) {
            int next = (int)_active + ((keyData & Keys.Shift) == 0 ? 1 : -1);

            if (next >= 0 && next <= (int)(_previewing ? Part.Marker : Part.Max)) {
                _active = (Part)next;
                Invalidate();
                return true;
            }
        }

        return base.ProcessDialogKey(keyData);
    }

    protected override void OnGotFocus(EventArgs e) {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float low = XOf(_min), high = XOf(_max);

        using (var rail = new SolidBrush(Theme.SecondaryAction)) g.FillRectangle(rail, XOf(0), TrackY - 2, XOf(100) - XOf(0), 4);
        using (var lit = new SolidBrush(Theme.PrimaryAction)) g.FillRectangle(lit, low, TrackY - 3, high - low, 6);

        DrawBar(g, low, Part.Min);
        DrawBar(g, high, Part.Max);
        DrawValues(g, low, high);

        if (!_previewing) return;

        float x = XOf(_marker);
        PointF[] pointer = [new(x, MarkerY - 9), new(x + 7, MarkerY + 5), new(x - 7, MarkerY + 5)];
        using var fill = new SolidBrush(Theme.Warning);
        g.FillPolygon(fill, pointer);

        if (Focused && _active == Part.Marker) {
            using var edge = new Pen(Theme.Text, 1.5f);
            g.DrawPolygon(edge, pointer);
        }
    }

    private void DrawBar(Graphics g, float x, Part handle) {
        var bar = new RectangleF(x - (BarWidth / 2f), TrackY - (BarHeight / 2f), BarWidth, BarHeight);
        using var fill = new SolidBrush(Focused && _active == handle ? Theme.Link : Theme.Text);
        g.FillRectangle(fill, bar);
    }

    /// <summary>Each limit above its bar, pushed apart when the bars are close.</summary>
    private void DrawValues(Graphics g, float low, float high) {
        string min = _min.ToString(), max = _max.ToString();
        int minWidth = TextRenderer.MeasureText(g, min, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        int maxWidth = TextRenderer.MeasureText(g, max, Font, Size.Empty, TextFormatFlags.NoPadding).Width;

        int left = (int)(low - (minWidth / 2f)), right = (int)(high - (maxWidth / 2f));
        int overlap = left + minWidth + 6 - right;

        if (overlap > 0) {
            left -= overlap / 2;
            right += overlap - (overlap / 2);
        }

        int push = Math.Max(0, -left) - Math.Max(0, right + maxWidth - Width);
        TextRenderer.DrawText(g, min, Font, new Point(left + push, 0), ForeColor, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, max, Font, new Point(right + push, 0), ForeColor, TextFormatFlags.NoPadding);
    }
}
