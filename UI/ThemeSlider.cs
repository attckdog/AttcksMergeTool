using System.ComponentModel;

namespace AttcksMergeTool.UI;

/// <summary>
/// A thin seek or volume slider: the part behind the thumb is filled in the accent colour, and
/// pressing anywhere on it moves the thumb there.
/// </summary>
internal sealed class ThemeSlider : Control
{
    private int _value;
    private int _maximum = 100;
    private bool _hovered;
    private bool _dragging;

    public ThemeSlider() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.Slider;
        BackColor = Theme.Toolbar;
        TabStop = false;
    }

    public event EventHandler? ValueChanged;

    public int Minimum => 0;

    [DefaultValue(100)]
    public int Maximum {
        get => _maximum;
        init => _maximum = Math.Max(1, value);
    }

    [DefaultValue(0)]
    public int Value {
        get => _value;
        set {
            int clamped = Math.Clamp(value, Minimum, Maximum);
            if (clamped == _value) return;

            _value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Values to mark along the track, such as where chapters start.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<int> Ticks {
        get => _ticks;
        set {
            _ticks = value;
            Invalidate();
        }
    }

    private IReadOnlyList<int> _ticks = [];

    protected override Size DefaultSize => new(120, 24);

    private float ThumbRadius => LogicalToDeviceUnits(6);

    private float TrackWidth => Math.Max(1, Width - (2 * ThumbRadius) - 2);

    /// <summary>The value at <paramref name="x"/>, which is past either end when that is off the track.</summary>
    public int ValueAt(int x) => (int)Math.Round((x - ThumbRadius - 1) / TrackWidth * Maximum);

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        _dragging = true;
        Value = ValueAt(e.X);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (_dragging) Value = ValueAt(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        _dragging = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnMouseEnter(EventArgs e) {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e) {
        _hovered = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e) {
        float thickness = LogicalToDeviceUnits(4);
        float left = ThumbRadius + 1;
        float middle = Height / 2F;
        float x = left + (TrackWidth * _value / Maximum);

        Theme.FillRounded(e.Graphics, new RectangleF(left, middle - (thickness / 2), TrackWidth, thickness), thickness / 2, Theme.Border);
        if (x - left > thickness) {
            Theme.FillRounded(e.Graphics, new RectangleF(left, middle - (thickness / 2), x - left, thickness), thickness / 2, Theme.Link);
        }

        // Gaps in the track rather than lines on it, so they show on both colours.
        float gap = LogicalToDeviceUnits(2);
        using (var brush = new SolidBrush(BackColor)) {
            foreach (int tick in _ticks) {
                if (tick > 0 && tick < _maximum) e.Graphics.FillRectangle(brush, left + (TrackWidth * tick / Maximum) - (gap / 2), middle - thickness, gap, thickness * 2);
            }
        }

        float radius = _hovered || _dragging ? ThumbRadius : ThumbRadius * 0.8F;
        Theme.FillRounded(e.Graphics, new RectangleF(x - radius, middle - radius, radius * 2, radius * 2), radius, Theme.Text);
    }
}
