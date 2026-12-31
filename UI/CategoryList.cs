using System.ComponentModel;

using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// What the library can show, down its side, under headings: everything, playlists, tags and
/// authors, each with how many videos it holds.
/// </summary>
internal sealed class CategoryList : ListBox
{
    /// <param name="CanAdd">The kind a click on the heading's plus makes another of, or null for no plus.</param>
    private sealed record Heading(string Text, LibraryCategoryKind? CanAdd = null);

    private sealed record Entry(LibraryCategory Category, int Count);

    private List<object> _rows = [];
    private bool _filling;
    private int _chosen = -1;

    public CategoryList() {
        Dock = DockStyle.Fill;
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        DrawMode = DrawMode.OwnerDrawFixed;
        BackColor = Theme.SidePanel;
        ForeColor = Theme.Text;
        ItemHeight = Font.Height + LogicalToDeviceUnits(10);
        AccessibleName = "Library categories";
    }

    /// <summary>Raised when the user picks another category.</summary>
    public event Action<LibraryCategory>? Picked;

    /// <summary>Raised by a heading's plus, with what to make.</summary>
    public event Action<LibraryCategoryKind>? AddRequested;

    /// <summary>Raised by a right click on a category, after it was picked.</summary>
    public event Action<LibraryCategory, Point>? MenuRequested;

    /// <summary>Lists what the library has, with <paramref name="active"/> marked.</summary>
    public void Fill(VideoLibrary library, LibraryCategory active) {
        Entry Of(LibraryCategory category) => new(category, library.CountOf(category));

        List<object> rows = [new Heading("Library"), Of(LibraryCategory.All), Of(LibraryCategory.Favorites), Of(LibraryCategory.RecentlyAdded)];
        if (library.FlaggedCount > 0 || active.Is(LibraryCategory.FlaggedForDelete)) rows.Add(Of(LibraryCategory.FlaggedForDelete));

        rows.Add(new Heading("Playlists", LibraryCategoryKind.Playlist));
        rows.AddRange(library.Settings.Playlists.Select(playlist => new Entry(new LibraryCategory(LibraryCategoryKind.Playlist, playlist.Name), playlist.Videos.Count)));

        rows.Add(new Heading("Tags", LibraryCategoryKind.Tag));
        rows.AddRange(library.Settings.Tags.OrderBy(tag => tag.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(tag => Of(new LibraryCategory(LibraryCategoryKind.Tag, tag.Name))));

        List<Entry> authors = [.. library.Authors.Select(author => new Entry(new LibraryCategory(LibraryCategoryKind.Author, author.Name), author.Count))];

        // One with a single video is not listed, but can be on show.
        if (active.Kind == LibraryCategoryKind.Author && !authors.Any(entry => entry.Category.Is(active))) authors.Insert(0, Of(active));
        if (authors.Count > 0) rows.Add(new Heading("Authors"));
        rows.AddRange(authors);

        int chosen = rows.FindIndex(row => row is Entry entry && entry.Category.Is(active));
        if (rows.SequenceEqual(_rows) && chosen == _chosen && SelectedIndex == chosen) return;

        _filling = true;
        BeginUpdate();

        try {
            int top = Items.Count > 0 ? TopIndex : 0;
            _rows = rows;
            Items.Clear();
            Items.AddRange([.. rows]);
            _chosen = chosen;
            SelectedIndex = chosen;
            if (top < Items.Count) TopIndex = top;
        } finally {
            EndUpdate();
            _filling = false;
        }
    }

    protected override void OnSelectedIndexChanged(EventArgs e) {
        base.OnSelectedIndexChanged(e);
        if (_filling || SelectedIndex == _chosen) return;

        if (SelectedIndex >= 0 && _rows[SelectedIndex] is Entry entry) {
            _chosen = SelectedIndex;
            Picked?.Invoke(entry.Category);
            return;
        }

        // A heading: on past it with the arrow keys, or stay put for a click.
        int next = SelectedIndex + (SelectedIndex > _chosen ? 1 : -1);
        bool byKey = MouseButtons == MouseButtons.None && Math.Abs(SelectedIndex - _chosen) == 1;
        SelectedIndex = byKey && next >= 0 && next < _rows.Count && _rows[next] is Entry ? next : _chosen;
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);

        int row = IndexFromPoint(e.Location);
        if (row < 0 || row >= _rows.Count || !GetItemRectangle(row).Contains(e.Location)) return;

        if (e.Button == MouseButtons.Left && _rows[row] is Heading { CanAdd: { } kind } && e.X > ClientSize.Width - (ItemHeight * 2)) {
            // Once the click is over, or the dialog would open with the button still held.
            BeginInvoke(() => AddRequested?.Invoke(kind));
        }

        if (e.Button == MouseButtons.Right && _rows[row] is Entry entry) {
            SelectedIndex = row;
            MenuRequested?.Invoke(entry.Category, e.Location);
        }
    }

    /// <summary>What to say about the row at a point, or null for nothing.</summary>
    public string? TipAt(Point point) {
        int row = IndexFromPoint(point);
        if (row < 0 || row >= _rows.Count || !GetItemRectangle(row).Contains(point)) return null;

        return _rows[row] switch {
            Heading { CanAdd: LibraryCategoryKind.Playlist } => "Lists of videos that play in the order you choose. Click + to make one.",
            Heading { CanAdd: LibraryCategoryKind.Tag } => "Your own labels for videos. Click + to make one.",
            Heading { Text: "Authors" } => "From the name in brackets a file starts with, or the creator its script records. Only those with two or more videos are listed.",
            Entry { Category.Kind: LibraryCategoryKind.Favorites } => "Videos you marked with a star. (L marks the selected ones)",
            Entry { Category.Kind: LibraryCategoryKind.RecentlyAdded } => $"Added in the last {LibraryCategory.RecentDays} days, newest first.",
            Entry { Category.Kind: LibraryCategoryKind.FlaggedForDelete } => "Marked to be deleted. Nothing is deleted until you click Delete Flagged.",
            Entry { Category: { Kind: LibraryCategoryKind.Playlist or LibraryCategoryKind.Tag } category } => $"{category.Title}\nRight-click to rename or delete it.",
            Entry { Category: { Kind: LibraryCategoryKind.Author } category } => category.Title,
            _ => null
        };
    }

    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        Invalidate();
    }

    protected override void OnDrawItem(DrawItemEventArgs e) {
        if (e.Index < 0 || e.Index >= _rows.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;

        // Built off-screen and put up in one go; see NavList.
        using var image = new Bitmap(e.Bounds.Width, e.Bounds.Height);
        using Graphics g = Graphics.FromImage(image);
        var row = new Rectangle(Point.Empty, e.Bounds.Size);
        g.Clear(BackColor);

        const TextFormatFlags Flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        int inset = LogicalToDeviceUnits(10);
        int right = row.Right - LogicalToDeviceUnits(8);

        if (_rows[e.Index] is Heading heading) {
            using var bold = new Font(Font, FontStyle.Bold);
            TextRenderer.DrawText(g, heading.Text, bold, new Rectangle(LogicalToDeviceUnits(4), 0, row.Width, row.Height), Theme.MutedText, Flags | TextFormatFlags.Left);
            if (heading.CanAdd is not null) TextRenderer.DrawText(g, "+", bold, new Rectangle(0, 0, right, row.Height), Theme.Link, Flags | TextFormatFlags.Right);
        } else if (_rows[e.Index] is Entry entry) {
            bool selected = (e.State & DrawItemState.Selected) != 0;

            if (selected) {
                Theme.FillRounded(g, new RectangleF(0, 1, row.Width - 1, row.Height - 3), LogicalToDeviceUnits(4), Theme.SecondaryAction);
                float gap = row.Height * 0.28F;
                Theme.FillRounded(g, new RectangleF(0, gap, LogicalToDeviceUnits(3), row.Height - (2 * gap)), LogicalToDeviceUnits(1), Theme.Link);
            }

            string count = entry.Count.ToString("N0");
            int countWidth = TextRenderer.MeasureText(count, Font).Width;
            TextRenderer.DrawText(g, count, Font, new Rectangle(right - countWidth, 0, countWidth, row.Height), Theme.MutedText, Flags | TextFormatFlags.Right);
            TextRenderer.DrawText(g, entry.Category.Title, Font, new Rectangle(inset, 0, right - countWidth - inset - 4, row.Height), Theme.Text, Flags | TextFormatFlags.Left);
        }

        e.Graphics.DrawImage(image, e.Bounds);
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public new ObjectCollection Items => base.Items;
}
