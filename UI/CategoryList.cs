using System.ComponentModel;

using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// What the library can show, down its side, under headings: everything, playlists, tags and
/// authors, each with how many videos it holds. A click on a heading folds its rows away.
/// </summary>
internal sealed class CategoryList : ListBox
{
    /// <param name="CanAdd">The kind a click on the heading's plus makes another of, or null for no plus.</param>
    /// <param name="HoldsActive">Whether what is on show is among the rows folded away.</param>
    private sealed record Heading(string Text, LibraryCategoryKind? CanAdd, bool Collapsed, bool HoldsActive);

    private sealed record Entry(LibraryCategory Category, int Count);

    public const string PlaylistsHeading = "Playlists";
    public const string TagsHeading = "Tags";

    private List<object> _rows = [];
    private bool _filling;
    private int _chosen = -1;
    private LibraryCategory? _active;

    /// <summary>The heading the arrow keys stopped on, or null when they are on what is on show.</summary>
    private string? _keyHeading;

    /// <summary>Whether the selection is being moved by a key rather than the mouse.</summary>
    private bool _byKey;

    /// <summary>The heading the mouse button went down on, or null.</summary>
    private string? _pressed;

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

    /// <summary>Raised to fold a heading's rows away or bring them back, with its text.</summary>
    public event Action<string>? SectionToggled;

    /// <summary>Raised by a right click on a category, after it was picked.</summary>
    public event Action<LibraryCategory, Point>? MenuRequested;

    /// <summary>Lists what the library has, with <paramref name="active"/> marked.</summary>
    public void Fill(VideoLibrary library, LibraryCategory active) {
        Entry Of(LibraryCategory category) => new(category, library.CountOf(category));

        List<object> rows = [];
        int chosen = -1;

        void AddSection(string text, LibraryCategoryKind? canAdd, IEnumerable<Entry> entries) {
            List<Entry> section = [.. entries];
            int at = section.FindIndex(entry => entry.Category.Is(active));
            bool collapsed = library.Settings.CollapsedSections.Contains(text);

            // Folded away, what is on show is marked by its heading.
            if (at >= 0) chosen = collapsed ? rows.Count : rows.Count + 1 + at;
            rows.Add(new Heading(text, canAdd, collapsed, collapsed && at >= 0));
            if (!collapsed) rows.AddRange(section);
        }

        List<Entry> main = [Of(LibraryCategory.All), Of(LibraryCategory.Favorites), Of(LibraryCategory.RecentlyAdded)];
        if (library.FlaggedCount > 0 || active.Is(LibraryCategory.FlaggedForDelete)) main.Add(Of(LibraryCategory.FlaggedForDelete));
        AddSection("Library", null, main);

        AddSection(PlaylistsHeading, LibraryCategoryKind.Playlist,
            library.Settings.Playlists.Select(playlist => new Entry(new LibraryCategory(LibraryCategoryKind.Playlist, playlist.Name), playlist.Videos.Count)));

        AddSection(TagsHeading, LibraryCategoryKind.Tag, library.Settings.Tags.OrderBy(tag => tag.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(tag => Of(new LibraryCategory(LibraryCategoryKind.Tag, tag.Name))));

        List<Entry> authors = [.. library.Authors.Select(author => new Entry(new LibraryCategory(LibraryCategoryKind.Author, author.Name), author.Count))];

        // One with a single video is not listed, but can be on show.
        if (active.Kind == LibraryCategoryKind.Author && !authors.Any(entry => entry.Category.Is(active))) authors.Insert(0, Of(active));
        if (authors.Count > 0) AddSection("Authors", null, authors);

        // The keys stay on a heading through a refill, until something else is put on show.
        if (_active?.Is(active) != true) {
            _active = active;
            _keyHeading = null;
            Invalidate();
        }
        if (_keyHeading is not null && rows.FindIndex(row => row is Heading heading && heading.Text == _keyHeading) is var stop && stop >= 0) chosen = stop;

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
            _keyHeading = null;
            Picked?.Invoke(entry.Category);
            return;
        }

        // A heading: the keys stop on it, so that Enter can fold it. A click leaves the selection be.
        if (_byKey && SelectedIndex >= 0 && _rows[SelectedIndex] is Heading heading) {
            _chosen = SelectedIndex;
            _keyHeading = heading.Text;
        } else {
            SelectedIndex = _chosen;
        }
    }

    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e) {
        _byKey = true;
        base.OnKeyDown(e);

        if (e.KeyData != Keys.Enter || SelectedIndex < 0 || _rows[SelectedIndex] is not Heading heading) return;

        e.Handled = e.SuppressKeyPress = true;
        _keyHeading = heading.Text;
        SectionToggled?.Invoke(heading.Text);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);

        string? pressed = _pressed;
        _pressed = null;
        if (pressed is null || e.Button != MouseButtons.Left) return;

        // Once the list is done with the click, since the rows change under it.
        int row = IndexFromPoint(e.Location);
        if (row >= 0 && row < _rows.Count && _rows[row] is Heading heading && heading.Text == pressed && GetItemRectangle(row).Contains(e.Location)) {
            BeginInvoke(() => SectionToggled?.Invoke(pressed));
        }
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        _byKey = false;
        _pressed = null;
        base.OnMouseDown(e);

        int row = IndexFromPoint(e.Location);
        if (row < 0 || row >= _rows.Count || !GetItemRectangle(row).Contains(e.Location)) return;

        if (e.Button == MouseButtons.Left && _rows[row] is Heading { CanAdd: { } kind } && e.X > ClientSize.Width - (ItemHeight * 2)) {
            // Once the click is over, or the dialog would open with the button still held.
            BeginInvoke(() => AddRequested?.Invoke(kind));
        } else if (e.Button == MouseButtons.Left && _rows[row] is Heading heading) {
            _pressed = heading.Text;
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
            Heading { CanAdd: LibraryCategoryKind.Playlist } => "Lists of videos that play in the order you choose. Click + to make one, or the heading to hide or show them.",
            Heading { CanAdd: LibraryCategoryKind.Tag } => "Your own labels for videos. Click + to make one, or the heading to hide or show them.",
            Heading { Text: "Authors" } => "From the name in brackets a file starts with, or the creator its script records. Only those with two or more videos are listed. Click to hide or show them.",
            Heading => "Click to hide or show these.",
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
        int inset = LogicalToDeviceUnits(18);
        int right = row.Right - LogicalToDeviceUnits(8);

        // What is on show stays marked while the keys are on a heading.
        bool active = _rows[e.Index] is Heading { HoldsActive: true } || (_rows[e.Index] is Entry shown && _active?.Is(shown.Category) == true);
        if (active || (e.State & DrawItemState.Selected) != 0) Theme.FillRounded(g, new RectangleF(0, 1, row.Width - 1, row.Height - 3), LogicalToDeviceUnits(4), Theme.SecondaryAction);

        if (active) {
            float gap = row.Height * 0.28F;
            Theme.FillRounded(g, new RectangleF(0, gap, LogicalToDeviceUnits(3), row.Height - (2 * gap)), LogicalToDeviceUnits(1), Theme.Link);
        }

        if (_rows[e.Index] is Heading heading) {
            using var bold = new Font(Font, FontStyle.Bold);
            TextRenderer.DrawText(g, heading.Collapsed ? "\u25B8" : "\u25BE", Font, new Rectangle(LogicalToDeviceUnits(4), 0, inset - LogicalToDeviceUnits(4), row.Height), Theme.MutedText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, heading.Text, bold, new Rectangle(inset, 0, right - (2 * inset), row.Height), Theme.MutedText, Flags | TextFormatFlags.Left);
            if (heading.CanAdd is not null) TextRenderer.DrawText(g, "+", bold, new Rectangle(0, 0, right, row.Height), Theme.Link, Flags | TextFormatFlags.Right);
        } else if (_rows[e.Index] is Entry entry) {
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
