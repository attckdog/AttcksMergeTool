using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>The library's rows: a picture, the name, who it is by, its tags and its scripts.</summary>
/// <remarks>
/// The list is a virtual one, which asks for a row only as it is drawn, so thousands of videos
/// cost no more than the few on show.
/// </remarks>
public sealed partial class LibraryView
{
    private const string FavoriteMark = "\u2605";
    private const string NotFavoriteMark = "\u2606";
    private const string DeleteMark = "\u2715";

    private readonly ListView _list = new DoubleBufferedListView {
        Dock = DockStyle.Fill,
        View = View.Details,
        HeaderStyle = ColumnHeaderStyle.None,
        FullRowSelect = true,
        MultiSelect = true,
        HideSelection = false,
        BorderStyle = BorderStyle.None,
        OwnerDraw = true,
        VirtualMode = true,
        ShowItemToolTips = true,
        AccessibleName = "Videos"
    };

    /// <summary>Rows are as tall as the list's images, which is the only way to set it.</summary>
    private readonly ImageList _rowHeight = new();

    private Font? _nameFont;

    private List<PlayerItem> _shown = [];
    private Dictionary<string, int> _rowOf = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Set while the rows are replaced, when the list reports selections that are not the user's.</summary>
    private bool _fillingRows;

    private void BuildRows() {
        _nameFont = new Font(Font.FontFamily, Font.Size * 1.12F, FontStyle.Bold);
        _rowHeight.ImageSize = new Size(1, Math.Min(256, LogicalToDeviceUnits(78)));

        _list.SmallImageList = _rowHeight;
        _list.BackColor = Theme.Well;
        _list.ForeColor = Theme.Text;
        _list.Columns.Add("Video", 400);

        _list.RetrieveVirtualItem += (_, e) => e.Item = e.ItemIndex < _shown.Count
            ? new ListViewItem(_shown[e.ItemIndex].Name) { ToolTipText = _shown[e.ItemIndex].VideoPath }
            : new ListViewItem(string.Empty);
        _list.DrawItem += DrawVideo;
        _list.Resize += (_, _) => FitColumn();
        _list.VisibleChanged += (_, _) => {
            // Unless the user has started on a search meanwhile.
            if (_focusWhenShown && _list.CanFocus && !_txtSearch.Modified) FocusList();
        };
        _list.ItemActivate += (_, _) => PlaySelected();
        _list.SelectedIndexChanged += (_, _) => SelectionChanged();
        _list.VirtualItemsSelectionRangeChanged += (_, _) => SelectionChanged();
        _list.MouseDown += ListMouseDown;
        _list.MouseMove += (_, e) => PreviewUnder(e.Location);
        _list.MouseLeave += (_, _) => _preview.Leave();
    }

    private bool _selectionPending;

    /// <summary>Counts the selection once it has settled: the list reports many rows one at a time.</summary>
    private void SelectionChanged() {
        if (_fillingRows || _selectionPending || !_list.IsHandleCreated) return;

        _selectionPending = true;
        _list.BeginInvoke(() => {
            _selectionPending = false;
            UpdateStatus();
        });
    }

    private void SelectAll() {
        for (int row = 0; row < _shown.Count; row++) _list.SelectedIndices.Add(row);
    }

    private PlayerItem? SelectedItem => _list.SelectedIndices.Count > 0 && _list.SelectedIndices[0] is var row && row < _shown.Count ? _shown[row] : null;

    private List<PlayerItem> SelectedItems() => [.. _list.SelectedIndices.Cast<int>().Where(row => row < _shown.Count).Select(row => _shown[row])];

    private void SelectOnly(int row) {
        if (row < 0 || row >= _shown.Count) return;

        _list.SelectedIndices.Clear();
        _list.SelectedIndices.Add(row);
        _list.FocusedItem = _list.Items[row];
        _list.EnsureVisible(row);
    }

    private void ScrollToTop() {
        if (_shown.Count > 0) _list.EnsureVisible(0);
    }

    private void ShowRows(List<PlayerItem> shown) {
        bool sameRows = shown.Count == _shown.Count
            && shown.Zip(_shown).All(pair => string.Equals(pair.First.VideoPath, pair.Second.VideoPath, StringComparison.OrdinalIgnoreCase));

        if (sameRows) {
            _shown = shown;
            _list.Invalidate();
            return;
        }

        string[] selected = [.. SelectedItems().Select(item => item.VideoPath)];
        _fillingRows = true;

        try {
            _list.SelectedIndices.Clear();
            _shown = shown;

            _rowOf = new Dictionary<string, int>(shown.Count, StringComparer.OrdinalIgnoreCase);
            for (int row = 0; row < shown.Count; row++) _rowOf[shown[row].VideoPath] = row;

            _list.VirtualListSize = shown.Count;

            foreach (string path in selected) {
                if (_rowOf.TryGetValue(path, out int row)) _list.SelectedIndices.Add(row);
            }
        } finally {
            _fillingRows = false;
        }

        _list.Invalidate();
    }

    /// <summary>
    /// Room for the scrollbar is kept whether it is there or not. Otherwise one appearing leaves the
    /// rows too wide for a moment, and the sideways scrollbar that brings up does not go again.
    /// </summary>
    private void FitColumn() =>
        _list.Columns[0].Width = Math.Max(100, _list.Width - SystemInformation.VerticalScrollBarWidth - 2);

    private void RedrawVideo(string path) {
        if (_rowOf.TryGetValue(path, out int row) && row < _list.VirtualListSize) _list.RedrawItems(row, row, invalidateOnly: true);
    }

    // --- Drawing ---

    /// <summary>Where the star goes, at the right end of a row; a click there marks a favorite.</summary>
    private Rectangle StarBounds(Rectangle row) {
        int size = LogicalToDeviceUnits(30);
        return new Rectangle(row.Right - size - LogicalToDeviceUnits(8), row.Y + ((row.Height - size) / 2), size, size);
    }

    private Rectangle PictureBounds(Rectangle row) {
        int gap = LogicalToDeviceUnits(7);
        int height = row.Height - (2 * gap) - 1;
        return new Rectangle(row.X + gap, row.Y + gap, height * ThumbnailStore.Width / ThumbnailStore.Height, height);
    }

    /// <summary>Plays the preview of the video whose picture is at <paramref name="point"/>, if the user wants them.</summary>
    private void PreviewUnder(Point point) {
        if (Settings.AnimatedPreviews && _list.HitTest(point).Item is { Index: >= 0 } row && row.Index < _shown.Count
            && PictureBounds(row.Bounds) is var picture && picture.Contains(point)
            && _shown[row.Index] is var item && _library.DetailsOf(item) is { } details) {
            _preview.Enter(item.VideoPath, _library.StampOf(item), details.DurationMs, picture.Size);
        } else {
            _preview.Leave();
        }
    }

    private void DrawVideo(object? sender, DrawListViewItemEventArgs e) {
        if (e.ItemIndex < 0 || e.ItemIndex >= _shown.Count || e.Bounds.Height <= 0) return;

        PlayerItem item = _shown[e.ItemIndex];
        VideoDetails? details = _library.DetailsOf(item);
        Graphics g = e.Graphics;
        Rectangle row = e.Bounds;

        // Not e.State, which says selected for every row of a list that keeps its selection on show.
        bool selected = _list.SelectedIndices.Contains(e.ItemIndex);
        Color background = selected ? Theme.Shade(Theme.PrimaryAction, -0.35F) : _list.BackColor;
        Color quiet = selected ? Theme.Text : Theme.MutedText;

        using (var brush = new SolidBrush(background)) g.FillRectangle(brush, row);
        using (var line = new Pen(Theme.Card)) g.DrawLine(line, row.Left, row.Bottom - 1, row.Right, row.Bottom - 1);

        Rectangle picture = PictureBounds(row);
        int gap = picture.X - row.X;
        int height = picture.Height;
        DrawPicture(g, picture, item, details);

        const TextFormatFlags Line = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        Rectangle star = StarBounds(row);
        int x = picture.Right + LogicalToDeviceUnits(12);
        int width = star.X - x - gap;
        int third = height / 3;

        Rectangle LineAt(int line) => new(x, picture.Y + (line * third), width, third);

        bool flagged = _library.IsFlagged(item);
        TextRenderer.DrawText(g, flagged ? $"{DeleteMark} {item.Name}" : item.Name, _nameFont, LineAt(0),
            flagged ? Theme.MissingValue : _playing is not null && string.Equals(_playing, item.VideoPath, StringComparison.OrdinalIgnoreCase) && !selected ? Theme.Link : Theme.Text, Line);

        List<string> about = [.. _library.AuthorsOf(item)];
        if (details is { Added.Year: > 1980 }) about.Add($"Added {details.Added:d MMM yyyy}");
        TextRenderer.DrawText(g, string.Join("  \u00B7  ", about), Font, LineAt(1), quiet, Line);

        DrawChips(g, LineAt(2), item, details, selected);

        bool favorite = _library.IsFavorite(item);
        TextRenderer.DrawText(g, favorite ? FavoriteMark : NotFavoriteMark, _titleFont, star, favorite ? Theme.Warning : Theme.InactiveText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private void DrawPicture(Graphics g, Rectangle bounds, PlayerItem item, VideoDetails? details) {
        // Its length says where in the video to take it.
        Image? image = _preview.FrameOf(item.VideoPath)
            ?? (details is null ? null : _thumbnails.Get(item.VideoPath, _library.StampOf(item), details.DurationMs, bounds.Size));

        if (image is not null) {
            g.DrawImage(image, bounds);
        } else {
            using var blank = new SolidBrush(Theme.Card);
            g.FillRectangle(blank, bounds);
        }

        if (_preview.IsLoading(item.VideoPath)) {
            DrawPictureLabel(g, "Loading...", bounds, right: false);
        }

        if (details?.DurationMs is not { } ms) return;

        var span = TimeSpan.FromMilliseconds(ms);
        string length = span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss") : span.ToString(@"m\:ss");
        DrawPictureLabel(g, length, bounds, right: true);
    }

    /// <summary>Text on a dark patch in a bottom corner of the picture.</summary>
    private void DrawPictureLabel(Graphics g, string text, Rectangle bounds, bool right) {
        Size size = TextRenderer.MeasureText(g, text, Font, Size.Empty, TextFormatFlags.NoPadding);
        var label = new Rectangle(right ? bounds.Right - size.Width - 8 : bounds.X + 2, bounds.Bottom - size.Height - 2, size.Width + 6, size.Height);

        using (var shade = new SolidBrush(Color.FromArgb(190, 0, 0, 0))) g.FillRectangle(shade, label);
        TextRenderer.DrawText(g, text, Font, label, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    /// <summary>The last line: how many axes and scripts, then the tags, each on a small card.</summary>
    private void DrawChips(Graphics g, Rectangle bounds, PlayerItem item, VideoDetails? details, bool selected) {
        int axes = PlayerFilter.AxisCountOf(item, details);

        List<(string Text, Color Colour)> chips = [axes switch {
            0 => ("No script", Theme.MutedText),
            1 => ("1 axis", Theme.Text),
            _ => ($"{axes} axes", Theme.Success)
        }];
        if (item.Versions.Count > 1) chips.Add(($"{item.Versions.Count} scripts", Theme.Text));
        chips.AddRange(_library.TagsOf(item).Select(tag => (tag, Theme.Link)));

        int x = bounds.X;

        foreach ((string text, Color colour) in chips) {
            int width = TextRenderer.MeasureText(g, text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + LogicalToDeviceUnits(12);
            if (x + width > bounds.Right) break;

            var chip = new Rectangle(x, bounds.Y + 1, width, bounds.Height - 1);
            Theme.FillRounded(g, chip, LogicalToDeviceUnits(4), selected ? Theme.Shade(Theme.PrimaryAction, -0.55F) : Theme.Card);
            TextRenderer.DrawText(g, text, Font, chip, colour, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            x += width + LogicalToDeviceUnits(5);
        }
    }

    private string? _playing;

    /// <summary>Marks the row of the video the player has.</summary>
    public void SetPlaying(string? path) {
        if (string.Equals(path, _playing, StringComparison.OrdinalIgnoreCase)) return;

        _playing = path;
        _list.Invalidate();
    }

    private void ListMouseDown(object? sender, MouseEventArgs e) {
        if (e.Button != MouseButtons.Left || _list.HitTest(e.Location).Item is not { } row || row.Index < 0 || row.Index >= _shown.Count) return;
        if (!StarBounds(row.Bounds).Contains(e.Location)) return;

        PlayerItem item = _shown[row.Index];

        // Once the list is done with the click: marking may take the row out of it.
        BeginInvoke(() => _library.SetFavorite([item], !_library.IsFavorite(item)));
    }
}
