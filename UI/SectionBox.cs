namespace AttcksMergeTool.UI;

/// <summary>
/// A group of related controls on a rounded card with its title inside, in place of the etched
/// outline a <see cref="GroupBox"/> draws. Its contents are docked in it as usual.
/// </summary>
internal sealed class SectionBox : GroupBox
{
    public SectionBox() {
        DoubleBuffered = true;
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        Padding = new Padding(LogicalToDeviceUnits(8));
    }

    private int CaptionHeight => Font.Height + LogicalToDeviceUnits(4);

    public override Rectangle DisplayRectangle => new(
        Padding.Left,
        Padding.Top + CaptionHeight,
        Math.Max(0, Width - Padding.Horizontal),
        Math.Max(0, Height - Padding.Vertical - CaptionHeight));

    /// <summary>
    /// The height that leaves <paramref name="content"/> for the controls inside. The box cuts
    /// off what does not fit rather than growing.
    /// </summary>
    public int HeightFor(int content) => content + Padding.Vertical + CaptionHeight;

    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Window);
        Theme.FillRounded(e.Graphics, new RectangleF(0.5F, 0.5F, Width - 2, Height - 2), LogicalToDeviceUnits(6), BackColor, Theme.Border);

        var caption = new Rectangle(Padding.Left, Padding.Top - LogicalToDeviceUnits(2), Width - Padding.Horizontal, CaptionHeight);
        TextRenderer.DrawText(e.Graphics, Text, Font, caption, Theme.MutedText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}
