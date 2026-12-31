using System.Diagnostics;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>What to play, and what it was picked from.</summary>
/// <param name="Start">The video to start with, or null for the first, or a random one when shuffling.</param>
public sealed record PlayRequest(string Title, IReadOnlyList<PlayerItem> Videos, PlayerItem? Start, Playlist? Playlist);

/// <summary>
/// The user's videos as a scrolling list or grid with pictures. Down the side is what to show - all of
/// them, a playlist, a tag or an author - and along the top a search and filters that narrow it.
/// </summary>
/// <remarks>
/// Split by concern: this file is the layout, the filters and what is on show; the list or grid
/// is in <c>LibraryView.Rows.cs</c>, playlists and tags in <c>LibraryView.Lists.cs</c>, and exporting
/// motion in <c>LibraryView.Export.cs</c>.
/// </remarks>
public sealed partial class LibraryView : UserControl
{
    private static readonly (string Text, ScriptFilter Filter)[] ScriptFilters = [
        ("Any script or none", ScriptFilter.All),
        ("With a script", ScriptFilter.AnyScript),
        ("Multi-axis", ScriptFilter.MultiAxis),
        ("Single-axis", ScriptFilter.SingleAxis),
        ("Several scripts", ScriptFilter.SeveralScripts),
        ("No script", ScriptFilter.NoScript)
    ];

    private static readonly (string Text, double? Min, double? Max)[] Lengths = [
        ("Any length", null, null),
        ("Under 5 minutes", null, 5),
        ("5 to 15 minutes", 5, 15),
        ("15 to 30 minutes", 15, 30),
        ("Over 30 minutes", 30, null)
    ];

    private static readonly (string Text, int? Days)[] Ages = [
        ("Added any time", null),
        ("Added today", 0),
        ("Added this week", 7),
        ("Added this month", 30),
        ("Added in 3 months", 91),
        ("Added this year", 365)
    ];

    private static readonly (string Text, PlayerSort Sort, bool Descending)[] Sorts = [
        ("Name, A to Z", PlayerSort.Name, false),
        ("Name, Z to A", PlayerSort.Name, true),
        ("Newest first", PlayerSort.Added, true),
        ("Oldest first", PlayerSort.Added, false),
        ("Longest first", PlayerSort.Length, true),
        ("Shortest first", PlayerSort.Length, false),
        ("Most axes first", PlayerSort.Axes, true)
    ];

    private readonly VideoLibrary _library;
    private readonly Action _saveSettings;
    private readonly ScriptPicker _scripts;
    private readonly ThumbnailLoader _thumbnails;

    /// <summary>Makes every picture again, for the button in the settings.</summary>
    public ThumbnailRemaker Remaker { get; }

    /// <summary>The same for the moving previews.</summary>
    public ThumbnailRemaker PreviewRemaker { get; }

    private readonly PreviewPlayer _preview;

    private readonly CategoryList _categories = new();
    private readonly Label _lblTitle = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(0) };
    private readonly Label _lblStatus = new() { AutoSize = true, ForeColor = Theme.MutedText, UseMnemonic = false, Margin = new Padding(10, 0, 0, 0) };

    private readonly TextBox _txtSearch = new() {
        PlaceholderText = "Search...  (Ctrl+F)",
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        AccessibleName = "Search"
    };

    private readonly ComboBox _cboScript = NewCombo("Script", ScriptFilters.Select(entry => entry.Text));
    private readonly ComboBox _cboLength = NewCombo("Length", Lengths.Select(entry => entry.Text));
    private readonly ComboBox _cboAge = NewCombo("Date added", Ages.Select(entry => entry.Text));
    private readonly ComboBox _cboSort = NewCombo("Order", Sorts.Select(entry => entry.Text));
    private readonly Button _btnClear = NewButton("Clear");

    private readonly Button _btnPlay = NewButton("Play");
    private readonly Button _btnShuffle = NewButton("Shuffle");
    private readonly Button _btnAddTo = NewButton("Add to Playlist \u25BE");
    private readonly Button _btnTags = NewButton("Tags \u25BE");
    private readonly Button _btnMore = NewButton("Playlist \u25BE");
    private readonly Button _btnDelete = NewButton("Delete Flagged...");
    private readonly Button _btnRescan = NewButton("Rescan");
    private readonly Button _btnFolders = NewButton("Folders...");

    private readonly Panel _empty = new() { Dock = DockStyle.Fill, BackColor = Theme.Well, Visible = false };
    private readonly Label _lblEmpty = new() { AutoSize = true, ForeColor = Theme.MutedText, UseMnemonic = false, Margin = new Padding(0, 0, 0, 12) };
    private readonly Button _btnEmpty = NewButton("Add Video Folders...");

    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 5 };
    private readonly Tips _toolTip = new();
    private readonly ContextMenuStrip _popup = new() { ShowImageMargin = false };
    private readonly System.Windows.Forms.Timer _typing = new() { Interval = 150 };

    private Font? _titleFont;

    /// <summary>What was last said, shown in place of the counts for a moment.</summary>
    private string? _message;
    private readonly System.Windows.Forms.Timer _messageTimer = new() { Interval = 5000 };

    private bool _loadingFilter;
    private string? _filledFor;

    /// <param name="saveSettings">Writes the settings to disk.</param>
    /// <param name="playing">Whether a video is playing, which pictures are not made in the background meanwhile for.</param>
    public LibraryView(VideoLibrary library, Action saveSettings, Func<string> ffmpegPath, Func<bool> playing) {
        _library = library;
        _saveSettings = saveSettings;
        _scripts = new ScriptPicker(library, this, ShowMessage);
        var pictures = new ThumbnailStore(ThumbnailStore.DefaultFolder, ProcessRunner.Default, ffmpegPath);
        _thumbnails = new ThumbnailLoader(pictures, playing);
        _preview = new PreviewPlayer(pictures, playing, RedrawPicture);
        _thumbnails.Loaded += RedrawVideo;

        Remaker = new ThumbnailRemaker(pictures, () => _library.Status is null ? Pictured() : [], playing);
        Remaker.Made += _thumbnails.Refresh;
        PreviewRemaker = new ThumbnailRemaker(pictures, () => _library.Status is null ? Pictured() : [], playing, previews: true);
        foreach (ThumbnailRemaker remaker in new[] { Remaker, PreviewRemaker }) {
            remaker.Changed += UpdateStatus;
            remaker.Finished += ShowMessage;
        }

        BuildUi();
        LoadFilter();

        _library.Changed += Reload;
        _library.DetailsChanged += Reload;
        _library.StatusChanged += LibraryStatusChanged;
        _library.Message += ShowMessage;

        Reload();
    }

    private PlayerSettings Settings => _library.Settings;

    private PlayerFilter Filter => Settings.Filter;

    private LibraryCategory Category => Settings.Category;

    /// <summary>The playlist on show, or null.</summary>
    private Playlist? ActivePlaylist => Category.Kind == LibraryCategoryKind.Playlist ? Settings.FindPlaylist(Category.Name) : null;

    private Playlist? ActiveTag => Category.Kind == LibraryCategoryKind.Tag ? Settings.FindTag(Category.Name) : null;

    /// <summary>Raised to play videos.</summary>
    public event Action<PlayRequest>? PlayRequested;

    /// <summary>Raised to open a playlist in the merge tool.</summary>
    public event Action<MergeProject>? MergeRequested;

    /// <summary>Raised to choose the library's folders.</summary>
    public event Action? FoldersRequested;

    /// <summary>Raised with videos about to be deleted, so that the player lets go of them.</summary>
    public event Action<IReadOnlyList<PlayerItem>>? Deleting;

    /// <summary>Raised with the paths of videos that were given new scripts.</summary>
    public event Action<IReadOnlySet<string>>? ScriptsWritten;

    // --- Layout ---

    private void BuildUi() {
        Size = new Size(1600, 1000);
        Dock = DockStyle.Fill;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        _titleFont = new Font(Font.FontFamily, Font.Size * 1.5F, FontStyle.Bold);
        _lblTitle.Font = _titleFont;
        _btnPlay.BackColor = Theme.PrimaryAction;
        _btnDelete.BackColor = Theme.DestructiveAction;

        BuildRows();
        BuildListMenu();
        Theme.StyleMenu(_popup);

        _categories.Picked += Show;
        _categories.SectionToggled += ToggleSection;
        _categories.AddRequested += kind => {
            // Or what was just made would be out of sight.
            string section = kind == LibraryCategoryKind.Playlist ? CategoryList.PlaylistsHeading : CategoryList.TagsHeading;
            if (Settings.CollapsedSections.Contains(section)) ToggleSection(section);

            if (kind == LibraryCategoryKind.Playlist) CreatePlaylist([], show: true);
            else CreateTag([], show: true);
        };
        _categories.MenuRequested += ShowCategoryMenu;

        _typing.Tick += (_, _) => {
            _typing.Stop();
            FilterChanged();
        };
        _messageTimer.Tick += (_, _) => {
            _messageTimer.Stop();
            _message = null;
            UpdateStatus();
        };

        _txtSearch.TextChanged += (_, _) => {
            // Once the typing pauses: filtering thousands of videos with every letter would drag.
            _typing.Stop();
            if (!_loadingFilter) _typing.Start();
        };

        foreach (ComboBox combo in new[] { _cboScript, _cboLength, _cboAge, _cboSort }) combo.SelectedIndexChanged += (_, _) => FilterChanged();
        _btnClear.Click += (_, _) => ClearFilter();

        _btnPlay.Click += (_, _) => PlayShown(shuffle: false);
        _btnShuffle.Click += (_, _) => PlayShown(shuffle: true);
        _btnAddTo.Click += (_, _) => Popup(_btnAddTo, FillAddToPlaylistMenu);
        _btnTags.Click += (_, _) => Popup(_btnTags, FillTagMenu);
        _btnMore.Click += (_, _) => Popup(_btnMore, items => FillCategoryMenu(items, Category));
        _btnDelete.Click += (_, _) => DeleteFlagged();
        _btnRescan.Click += async (_, _) => await _library.ScanAsync(full: true);
        _btnFolders.Click += (_, _) => FoldersRequested?.Invoke();
        _btnEmpty.Click += (_, _) => {
            if (Settings.VideoFolders.Count == 0) FoldersRequested?.Invoke();
            else ClearFilter();
        };

        _toolTip.SetToolTip(_txtSearch, "Finds videos whose name, author or tags have every word, in any order. (Ctrl+F)");
        _toolTip.SetToolTip(_cboScript, "Shows only videos with this kind of script. Multi-axis means movement on more than the stroke.");
        _toolTip.SetToolTip(_cboLength, "Shows only videos of this length.");
        _toolTip.SetToolTip(_cboAge, "Shows only videos whose file arrived in its folder this recently.");
        _toolTip.SetToolTip(_cboSort, "The order the videos are listed and played in. A playlist keeps its own order.");
        _toolTip.SetToolTip(_btnClear, "Clears the search and every filter.");
        _toolTip.SetToolTip(_btnMore, "Rename, delete, repeat, shuffle or merge what is on show.");
        _toolTip.SetToolTip(_btnPlay, "Plays the videos on show, from the first selected, or from the top.");
        _toolTip.SetToolTip(_btnShuffle, "Plays the videos on show in a random order.");
        _toolTip.SetToolTip(_btnAddTo, "Puts the selected videos in a playlist.");
        _toolTip.SetToolTip(_btnTags, "Puts your own tags on the selected videos. Select many with Shift or Ctrl. The files are not changed.");
        _toolTip.SetToolTip(_btnRescan, "Looks through every folder again. Changes are usually found by themselves; use this if one was missed.");
        _toolTip.SetToolTip(_btnFolders, "Chooses the folders your videos and funscripts are in.");
        _toolTip.SetToolTip(_btnDelete, "Sends every video flagged for delete, and the funscripts beside it, to the Recycle Bin. It lists them and asks first. A network drive has no Recycle Bin, so videos there are deleted for good.");
        _toolTip.SetToolTip(_categories, _categories.TipAt);

        var heading = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        heading.Controls.AddRange([_lblTitle, _lblStatus]);
        _lblStatus.Anchor = AnchorStyles.Bottom;
        _lblStatus.Margin = new Padding(10, 0, 0, 4);

        _txtSearch.Width = LogicalToDeviceUnits(200);
        FlowLayoutPanel filters = Row(_txtSearch, _cboScript, _cboLength, _cboAge, _cboSort, _btnClear);
        FlowLayoutPanel actions = Row(_btnPlay, _btnShuffle, _btnAddTo, _btnTags, _btnMore, _btnDelete, _btnRescan, _btnFolders);

        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(12, 10, 12, 6) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.Controls.Add(heading);
        top.Controls.Add(filters);
        top.Controls.Add(actions);

        var center = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Location = new Point(LogicalToDeviceUnits(24), LogicalToDeviceUnits(24)) };
        center.Controls.AddRange([_lblEmpty, _btnEmpty]);
        _empty.Controls.Add(center);

        var side = new Panel { Dock = DockStyle.Fill, BackColor = Theme.SidePanel, Padding = new Padding(8) };
        side.Controls.Add(_categories);

        _split.BackColor = Theme.Border;
        _split.SplitterWidth = 1;
        _split.Panel1.Controls.Add(side);
        _split.Panel2.BackColor = Theme.Window;
        _split.Panel2.Controls.Add(_list);
        _split.Panel2.Controls.Add(_empty);
        _split.Panel2.Controls.Add(top);

        Controls.Add(_split);
    }

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);

        BeginInvoke(() => {
            _split.Panel1MinSize = LogicalToDeviceUnits(140);
            _split.SplitterDistance = Math.Min(LogicalToDeviceUnits(220), _split.Width / 3);
        });
    }

    private static FlowLayoutPanel Row(params Control[] controls) {
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4) };
        row.Controls.AddRange(controls);

        // Every control in the middle of its row, whatever its height.
        foreach (Control control in controls) {
            control.Anchor = AnchorStyles.None;
            control.Margin = new Padding(0, 2, 6, 2);
        }

        return row;
    }

    private static Button NewButton(string caption) => new ThemeButton { Text = caption, AutoSize = true };

    private static ComboBox NewCombo(string name, IEnumerable<string> items) {
        var combo = new ComboBox {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Theme.Field,
            ForeColor = Theme.Text,
            AccessibleName = name
        };

        combo.Items.AddRange([.. items]);
        combo.Width = combo.Items.Cast<string>().Max(item => TextRenderer.MeasureText(item, combo.Font).Width) + SystemInformation.VerticalScrollBarWidth + 12;
        combo.SelectedIndex = 0;

        return combo;
    }

    /// <summary>Opens a menu under a button, filled as it opens.</summary>
    private void Popup(Control button, Action<ToolStripItemCollection> fill) {
        _popup.Items.Clear();
        fill(_popup.Items);
        _popup.Show(button, new Point(0, button.Height));
    }

    // --- What is on show ---

    /// <summary>Folds the rows under a heading of the side list away, or brings them back.</summary>
    private void ToggleSection(string section) {
        if (!Settings.CollapsedSections.Remove(section)) Settings.CollapsedSections.Add(section);
        _saveSettings();
        _categories.Fill(_library, Category);
    }

    /// <summary>Shows another category, from the top.</summary>
    private void Show(LibraryCategory category) {
        Settings.Category = category;
        _saveSettings();
        Reload();
        ScrollToTop();
    }

    /// <summary>Takes up everything there is to show, keeping the selection and the scroll position.</summary>
    private void Reload() {
        // A playlist or tag that is gone, or an author with no videos left, gives way to everything.
        bool gone = Category.Kind switch {
            LibraryCategoryKind.Playlist => ActivePlaylist is null,
            LibraryCategoryKind.Tag => ActiveTag is null,
            _ => false
        };
        if (gone) Settings.Category = LibraryCategory.All;

        // Not while a menu is open: its entries are for the rows as they are.
        if (_listMenu.Visible) {
            _reloadAfterMenu = true;
            return;
        }

        ShowRows(_library.Query(Category, Filter));
        _categories.Fill(_library, Category);
        UpdateStatus();
        FillThumbnails();
    }

    private void LibraryStatusChanged() {
        UpdateStatus();
        FillThumbnails();
    }

    /// <summary>Has the pictures of the whole library made, once it has been read, which is when their lengths are known.</summary>
    private void FillThumbnails() {
        if (_library.Status is not null || _library.Items.Count == 0) return;

        // Once for each set of videos.
        string set = $"{_library.Items.Count}|{_library.Items[0].VideoPath}|{_library.Items[^1].VideoPath}";
        if (set == _filledFor) return;

        // The library is listed before its lengths are read, and without one a picture is of the first frame.
        if (_library.Items.Any(item => _library.DetailsOf(item) is null)) return;

        _filledFor = set;
        _thumbnails.Fill(Pictured());
    }

    /// <summary>Every video, with what its picture is made from.</summary>
    private List<(string Video, FileStamp? Stamp, int? DurationMs)> Pictured() =>
        [.. _library.Items.Select(item => (item.VideoPath, _library.StampOf(item), _library.DetailsOf(item)?.DurationMs))];

    private void UpdateStatus() {
        _lblTitle.Text = Category.Title;

        string text = $"{_shown.Count:N0} video{(_shown.Count == 1 ? "" : "s")}";
        long totalMs = _shown.Sum(item => (long)(_library.DetailsOf(item)?.DurationMs ?? 0));
        if (totalMs > 0) text += $" \u00B7 {Duration(totalMs)}";

        if (Category.Kind == LibraryCategoryKind.All && _library.CopyCount is > 0 and var copies) text += $" \u00B7 {copies:N0} cop{(copies == 1 ? "y" : "ies")} hidden";

        if (ActivePlaylist is { } playlist) {
            int found = playlist.Videos.Count(path => _library.Find(path) is not null);
            if (found > _shown.Count) text += $" \u00B7 {found - _shown.Count:N0} hidden by the filter";
            if (playlist.Videos.Count > found) text += $" \u00B7 {playlist.Videos.Count - found:N0} not in the library";
        }

        if (_list.SelectedIndices.Count > 1) text += $" \u00B7 {_list.SelectedIndices.Count:N0} selected";
        if (_library.Status is { } status) text += $" \u00B7 {status}";

        if (Remaker.Running) text += $" \u00B7 {Remaker.Status}";
        if (PreviewRemaker.Running) text += $" \u00B7 {PreviewRemaker.Status}";
        _lblStatus.Text = _message ?? text;
        _lblStatus.ForeColor = _message is null ? Theme.MutedText : Theme.Link;

        bool selected = _list.SelectedIndices.Count > 0;
        _btnPlay.Enabled = _btnShuffle.Enabled = _shown.Count > 0;
        _btnAddTo.Enabled = _btnTags.Enabled = selected;
        _btnMore.Visible = ActivePlaylist is not null || ActiveTag is not null;
        _btnMore.Text = ActiveTag is not null ? "Edit Tag \u25BE" : "Playlist \u25BE";
        _btnDelete.Visible = _library.FlaggedCount > 0;
        _btnDelete.Text = $"Delete Flagged ({_library.FlaggedCount:N0})...";
        _btnClear.Enabled = Filter.IsActive;

        // These have an order of their own.
        _cboSort.Enabled = !VideoLibrary.HasOwnOrder(Category);

        UpdateEmpty();
    }

    private void UpdateEmpty() {
        bool noFolders = Settings.VideoFolders.Count == 0;
        bool empty = _shown.Count == 0 && (noFolders || _library.Status is null || _library.Items.Count > 0);

        if (empty) {
            _lblEmpty.Text = noFolders ? "Your videos appear here once you say which folders they are in."
                : Filter.IsActive ? "Nothing here matches the search and filters."
                : Category.Kind switch {
                    LibraryCategoryKind.Playlist or LibraryCategoryKind.Tag => $"Nothing is in {Category.Title} yet. Select videos in All Videos and use {(ActiveTag is null ? "Add to Playlist" : "Tags")}.",
                    LibraryCategoryKind.Favorites => "No favorites yet. Click the star on a video, or press L.",
                    LibraryCategoryKind.RecentlyAdded => $"No videos were added in the last {LibraryCategory.RecentDays} days.",
                    _ => "No videos were found."
                };
            _btnEmpty.Text = noFolders ? "Add Video Folders..." : "Clear Filters";
            _btnEmpty.Visible = noFolders || Filter.IsActive;
        }

        // Hiding it hands the keys to whatever is next; it is to have them back.
        if (empty && _list.Focused) _focusWhenShown = true;

        _empty.Visible = empty;
        _list.Visible = !empty;
    }

    /// <summary>Tells the user something, beside the title, for a few seconds.</summary>
    public void ShowMessage(string text) {
        _message = text;
        _messageTimer.Stop();
        _messageTimer.Start();
        UpdateStatus();
    }

    private static string Duration(long ms) {
        var span = TimeSpan.FromMilliseconds(ms);
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours:N0} h {span.Minutes} min" : $"{Math.Max(1, (int)Math.Round(span.TotalMinutes))} min";
    }

    // --- Filter ---

    private void LoadFilter() {
        _loadingFilter = true;

        try {
            // The library's own categories do this now.
            Filter.Flags = FlagFilter.All;

            _txtSearch.Text = Filter.Text;
            _cboScript.SelectedIndex = Math.Max(0, Array.FindIndex(ScriptFilters, entry => entry.Filter == Filter.Script));
            _cboLength.SelectedIndex = Math.Max(0, Array.FindIndex(Lengths, entry => entry.Min == Filter.MinMinutes && entry.Max == Filter.MaxMinutes));
            _cboAge.SelectedIndex = Math.Max(0, Array.FindIndex(Ages, entry => entry.Days == Filter.AddedWithinDays));
            _cboSort.SelectedIndex = Math.Max(0, Array.FindIndex(Sorts, entry => entry.Sort == Filter.Sort && entry.Descending == Filter.Descending));
        } finally {
            _loadingFilter = false;
        }

        SaveFilter();
    }

    private void SaveFilter() {
        Filter.Text = _txtSearch.Text;
        Filter.Script = ScriptFilters[_cboScript.SelectedIndex].Filter;
        (_, Filter.MinMinutes, Filter.MaxMinutes) = Lengths[_cboLength.SelectedIndex];
        Filter.AddedWithinDays = Ages[_cboAge.SelectedIndex].Days;
        (_, Filter.Sort, Filter.Descending) = Sorts[_cboSort.SelectedIndex];
    }

    private void FilterChanged() {
        if (_loadingFilter) return;

        SaveFilter();
        Reload();
        ScrollToTop();
    }

    private void ClearFilter() {
        Settings.Filter = new PlayerFilter { Sort = Filter.Sort, Descending = Filter.Descending };
        LoadFilter();
        Reload();
    }

    /// <summary>Puts the caret in the search field.</summary>
    public void FocusSearch() {
        _txtSearch.Focus();
        _txtSearch.SelectAll();
    }

    /// <summary>Gives the list the keys, as the view comes on show.</summary>
    public void FocusList() {
        _focusWhenShown = !_list.CanFocus;
        if (!_focusWhenShown) _list.Focus();
    }

    /// <summary>Set when the list was to have the keys but had no videos to show yet.</summary>
    private bool _focusWhenShown;

    // --- Keys ---

    /// <summary>Takes a key pressed anywhere in the window while the library is on show. False leaves it to the control.</summary>
    /// <param name="typing">Whether the focus is in a field that takes text.</param>
    /// <param name="player">Runs a command that is the player's.</param>
    public bool HandleKey(Keys keyData, bool typing, Func<PlayerCommand, bool> player) {
        if (_txtSearch.Focused && keyData is (Keys.Escape or Keys.Enter or Keys.Down)) {
            FocusList();
            if (_list.SelectedIndices.Count == 0) SelectOnly(0);
            return true;
        }

        if (keyData == (Keys.Control | Keys.A) && !typing) {
            SelectAll();
            return true;
        }

        if (PlayerHotkeys.Find(keyData, typing, inList: true) is not { } command) return false;

        switch (command) {
            case PlayerCommand.FocusFilter:
                FocusSearch();
                return true;
            case PlayerCommand.ToggleFavorite:
                ToggleFlag(favorite: true);
                return true;
            case PlayerCommand.ToggleDeleteFlag:
                ToggleFlag(favorite: false);
                return true;
            case PlayerCommand.NextScript when SelectedItem is { } item:
                _scripts.Next(item);
                return true;
            case PlayerCommand.MoveUpInPlaylist:
                MoveInPlaylist(-1);
                return true;
            case PlayerCommand.MoveDownInPlaylist:
                MoveInPlaylist(1);
                return true;
            default:
                return (command == PlayerCommand.ShowKeys || PlayerHotkeys.WorksFromLibrary(command)) && player(command);
        }
    }

    // --- Doing things with videos ---

    private void PlaySelected() {
        if (SelectedItem is { } item) Play(item);
    }

    private void Play(PlayerItem? start) => PlayRequested?.Invoke(new PlayRequest(Category.Title, _shown, start, ActivePlaylist));

    private void PlayShown(bool shuffle) {
        Settings.Shuffle = shuffle;
        _saveSettings();
        Play(shuffle ? null : SelectedItem);
    }

    /// <summary>Marks every selected video, or unmarks them if all of them are marked.</summary>
    private void ToggleFlag(bool favorite) {
        List<PlayerItem> items = SelectedItems();
        if (items.Count == 0) return;

        bool on = !items.All(favorite ? _library.IsFavorite : _library.IsFlagged);

        if (favorite) _library.SetFavorite(items, on);
        else _library.SetFlagged(items, on);

        string what = items.Count == 1 ? items[0].Name : $"{items.Count:N0} videos";
        ShowMessage(favorite
            ? on ? $"{FavoriteMark} Favorite: {what}" : $"Not a favorite: {what}"
            : on ? $"{DeleteMark} Flagged for delete: {what}" : $"Delete flag removed: {what}");
    }

    private void ShowInFolder(PlayerItem item) {
        if (!File.Exists(item.VideoPath)) {
            ShowMessage($"{item.Name} is no longer there. Rescan to refresh the list");
            return;
        }

        try {
            using Process? process = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.VideoPath}\""));
        } catch (System.ComponentModel.Win32Exception ex) {
            ShowMessage($"Could not open the folder: {ex.Message}");
        }
    }

    private static bool HasNoRecycleBin(string path) {
        try {
            return Path.GetPathRoot(Path.GetFullPath(path)) is not { } root || root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType != DriveType.Fixed;
        } catch (ArgumentException) {
            return true;
        }
    }

    /// <summary>Sends every video flagged for delete to the Recycle Bin, once the user has confirmed it.</summary>
    private void DeleteFlagged() {
        List<PlayerItem> doomed = _library.Doomed();

        if (doomed.Count == 0) {
            Reload();
            ShowMessage("None of the flagged videos are there any more");
            return;
        }

        int scripts = doomed.Sum(item => _library.ScriptsDeletedWith(item).Count);
        long bytes = doomed.Sum(item => new FileInfo(item.VideoPath).Length);
        string list = string.Join("\n", doomed.Take(15).Select(item => "  " + item.Name)) + (doomed.Count > 15 ? $"\n  ...and {doomed.Count - 15} more" : string.Empty);

        DialogResult answer = MessageBox.Show(this,
            $"Send {doomed.Count} video{(doomed.Count == 1 ? "" : "s")} ({bytes / 1024.0 / 1024 / 1024:0.0} GB)"
            + (scripts > 0 ? $" and the {scripts} funscript{(scripts == 1 ? "" : "s")} beside them" : string.Empty)
            + $" to the Recycle Bin?\n\n{list}"
            + (doomed.Any(item => HasNoRecycleBin(item.VideoPath)) ? "\n\nWarning: some of these are on a network drive, which has no Recycle Bin. They will be deleted for good." : string.Empty),
            "Delete Flagged Videos", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.OK) return;

        // VLC holds the file open while it plays.
        Deleting?.Invoke(doomed);
        List<string> failures = _library.Delete(doomed);

        if (failures.Count > 0) {
            MessageBox.Show(this, "Could not delete:\n\n" + string.Join("\n", failures), "Delete Flagged Videos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        int deleted = doomed.Count(item => !File.Exists(item.VideoPath));
        ShowMessage($"Deleted {deleted} video{(deleted == 1 ? "" : "s")}");
    }

    /// <remarks>The list itself is not told when it is the view that is hidden.</remarks>
    protected override void OnVisibleChanged(EventArgs e) {
        base.OnVisibleChanged(e);
        WatchPreviews();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _library.Changed -= Reload;
            _library.DetailsChanged -= Reload;
            _library.StatusChanged -= LibraryStatusChanged;
            _library.Message -= ShowMessage;

            foreach (ThumbnailRemaker remaker in new[] { Remaker, PreviewRemaker }) {
                remaker.Changed -= UpdateStatus;
                remaker.Dispose();
            }
            _thumbnails.Dispose();
            _watch.Dispose();
            _preview.Dispose();
            _typing.Dispose();
            _messageTimer.Dispose();
            _toolTip.Dispose();
            _popup.Dispose();
            _listMenu.Dispose();
            _rowHeight.Dispose();
            _nameFont?.Dispose();
            _titleFont?.Dispose();
        }

        base.Dispose(disposing);
    }
}
