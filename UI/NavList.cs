namespace AttcksMergeTool.UI;

/// <summary>The list of pages down the left of a dialog, with the open one marked by an accent bar.</summary>
internal sealed class NavList : ListBox
{
    public NavList() {
        Dock = DockStyle.Fill;
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        DrawMode = DrawMode.OwnerDrawFixed;
        BackColor = Theme.SidePanel;
        ForeColor = Theme.Text;
        ItemHeight = Font.Height + LogicalToDeviceUnits(12);
    }

    /// <summary>The width that shows every page's name in full.</summary>
    public int FittedWidth =>
        Items.Cast<object>().Max(item => TextRenderer.MeasureText(item.ToString(), Font).Width) + LogicalToDeviceUnits(24);

    /// <summary>The row at a point, or -1 below the last.</summary>
    public int RowAt(Point point) {
        int row = IndexFromPoint(point);
        return row >= 0 && row < Items.Count && GetItemRectangle(row).Contains(point) ? row : -1;
    }

    protected override void OnFontChanged(EventArgs e) {
        base.OnFontChanged(e);
        ItemHeight = Font.Height + LogicalToDeviceUnits(12);
    }

    protected override void OnDrawItem(DrawItemEventArgs e) {
        if (e.Index < 0 || e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;

        // Built off-screen and put up in one go. Drawn straight onto the list, a selected row
        // could be left showing its box without the text.
        using var image = new Bitmap(e.Bounds.Width, e.Bounds.Height);
        using Graphics g = Graphics.FromImage(image);
        var row = new Rectangle(Point.Empty, e.Bounds.Size);
        g.Clear(BackColor);

        bool selected = (e.State & DrawItemState.Selected) != 0;

        if (selected) {
            var box = new RectangleF(row.X, row.Y + 1, row.Width - 1, row.Height - 3);
            Theme.FillRounded(g, box, LogicalToDeviceUnits(4), Theme.SecondaryAction);

            float inset = row.Height * 0.28F;
            var bar = new RectangleF(row.X, row.Y + inset, LogicalToDeviceUnits(3), row.Height - (2 * inset));
            Theme.FillRounded(g, bar, LogicalToDeviceUnits(1), Theme.Link);
        }

        var text = new Rectangle(row.X + LogicalToDeviceUnits(10), row.Y, row.Width - LogicalToDeviceUnits(12), row.Height);
        TextRenderer.DrawText(g, Items[e.Index].ToString(), Font, text, selected ? Theme.Text : Theme.MutedText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        e.Graphics.DrawImage(image, e.Bounds);
    }
}
