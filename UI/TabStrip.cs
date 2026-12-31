using System.ComponentModel;

namespace AttcksMergeTool.UI;

/// <summary>A row of page names along the top of a view, the open one underlined.</summary>
internal sealed class TabStrip : Control
{
    private readonly List<string> _tabs = [];
    private int _selected = -1;
    private int _hovered = -1;

    public TabStrip() {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.SidePanel;
        AccessibleRole = AccessibleRole.PageTabList;
        Fit();
    }

    public event EventHandler? SelectedIndexChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex {
        get => _selected;
        set {
            if (value == _selected || value < 0 || value >= _tabs.Count) return;

            _selected = value;
            AccessibleName = _tabs[value];
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Add(string name) {
        _tabs.Add(name);
        Invalidate();
    }

    private void Fit() => Height = Font.Height + LogicalToDeviceUnits(20);

    private IEnumerable<Rectangle> TabBounds() {
        int x = LogicalToDeviceUnits(8);

        foreach (string tab in _tabs) {
            int width = TextRenderer.MeasureText(tab, Font).Width + LogicalToDeviceUnits(24);
            yield return new Rectangle(x, 0, width, Height);
            x += width;
        }
    }

    /// <summary>The tab at a point, or -1 when there is none.</summary>
    public int TabAt(Point point) => TabBounds().ToList().FindIndex(tab => tab.Contains(point));

    protected override void OnFontChanged(EventArgs e) {
        base.OnFontChanged(e);
        Fit();
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);

        int over = TabAt(e.Location);
        if (over == _hovered) return;

        _hovered = over;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        _hovered = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && TabAt(e.Location) is var tab and >= 0) SelectedIndex = tab;
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left) SelectedIndex--;
        if (e.KeyCode == Keys.Right) SelectedIndex++;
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
        g.Clear(BackColor);

        using (var line = new Pen(Theme.Border)) g.DrawLine(line, 0, Height - 1, Width, Height - 1);

        int index = 0;
        foreach (Rectangle tab in TabBounds()) {
            bool selected = index == _selected;

            TextRenderer.DrawText(g, _tabs[index], Font, tab, selected || index == _hovered ? Theme.Text : Theme.MutedText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            if (selected) {
                int inset = LogicalToDeviceUnits(10);
                using var accent = new SolidBrush(Focused ? Theme.Text : Theme.Link);
                g.FillRectangle(accent, tab.X + inset, tab.Bottom - LogicalToDeviceUnits(3), tab.Width - (2 * inset), LogicalToDeviceUnits(3));
            }

            index++;
        }
    }
}
