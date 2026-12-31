namespace AttcksMergeTool.UI;

/// <summary>
/// A strip of controls along the top or bottom of a window, with a hairline on its inner edge.
/// It is as tall as what it holds, at any text size, and centres each control in it.
/// </summary>
internal sealed class BarPanel : FlowLayoutPanel
{
    /// <param name="edge">Top for a toolbar, or bottom for a dialog's buttons, which fill from the right.</param>
    public BarPanel(DockStyle edge) {
        Dock = edge;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Theme.Toolbar;
        Padding = new Padding(LogicalToDeviceUnits(8));

        if (edge == DockStyle.Bottom) FlowDirection = FlowDirection.RightToLeft;
    }

    /// <summary>Adds a thin upright line, to set the controls after it apart from those before.</summary>
    public void AddSeparator() => Controls.Add(new Panel {
        BackColor = Theme.Border,
        Size = new Size(1, Font.Height + LogicalToDeviceUnits(4)),
        Margin = new Padding(LogicalToDeviceUnits(8), 0, LogicalToDeviceUnits(8), 0)
    });

    protected override void OnControlAdded(ControlEventArgs e) {
        if (e.Control is { } control) {
            // No anchor centres a control in its row, which an uneven margin would undo.
            control.Anchor = AnchorStyles.None;
            control.Margin = new Padding(control.Margin.Left, 2, control.Margin.Right, 2);
        }

        base.OnControlAdded(e);
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);

        int y = Dock == DockStyle.Bottom ? 0 : Height - 1;
        using var line = new Pen(Theme.Border);
        e.Graphics.DrawLine(line, 0, y, Width, y);
    }

    protected override void OnResize(EventArgs eventargs) {
        base.OnResize(eventargs);
        Invalidate();
    }
}
