namespace AttcksMergeTool.UI;

/// <summary>
/// A flat, rounded button in the app's palette. <see cref="Control.BackColor"/> is its fill, and
/// says what kind of button it is: <see cref="Theme.SecondaryAction"/> unless it is set.
/// </summary>
/// <remarks>
/// Drawn by hand because the system's flat style outlines every button in its text colour and
/// greys a disabled one's caption without touching its fill, which left a disabled Cancel as
/// black on bright red.
/// </remarks>
internal sealed class ThemeButton : Button
{
    private bool _hovered;
    private bool _pressed;

    public ThemeButton() {
        FlatStyle = FlatStyle.Flat;
        BackColor = Theme.SecondaryAction;
        ForeColor = Theme.Text;
    }

    public override Size GetPreferredSize(Size proposedSize) {
        Size text = TextRenderer.MeasureText(Text, Font);

        return new Size(
            text.Width + LogicalToDeviceUnits(14) + Padding.Horizontal,
            text.Height + LogicalToDeviceUnits(9) + Padding.Vertical);
    }

    protected override void OnMouseEnter(EventArgs e) {
        _hovered = true;
        base.OnMouseEnter(e);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) {
        _hovered = false;
        base.OnMouseLeave(e);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        _pressed = e.Button == MouseButtons.Left;
        base.OnMouseDown(e);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        _pressed = false;
        base.OnMouseUp(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e) {
        // A button disabled by its own click never sees the pointer go.
        _hovered = _pressed = false;
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
        Color behind = Parent?.BackColor ?? Theme.Window;
        e.Graphics.Clear(behind);

        Color fill = !Enabled ? Theme.Shade(behind, 0.04F)
            : _pressed ? Theme.Shade(BackColor, -0.15F)
            : _hovered ? Theme.Shade(BackColor, 0.12F)
            : BackColor;

        bool focused = Focused && ShowFocusCues;
        Color border = focused ? Theme.Text : Enabled ? Theme.Shade(fill, 0.1F) : Theme.Border;

        Theme.FillRounded(e.Graphics, new RectangleF(0.5F, 0.5F, Width - 2, Height - 2), LogicalToDeviceUnits(4), fill, border);

        TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        if (!ShowKeyboardCues) flags |= TextFormatFlags.HidePrefix;

        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Theme.InactiveText, flags);
    }
}
