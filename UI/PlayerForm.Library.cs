using System.Collections.Concurrent;
using System.Diagnostics;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

using Microsoft.VisualBasic.FileIO;

using LogLevel = AttcksMergeTool.Services.LogLevel;

namespace AttcksMergeTool.UI;

/// <summary>The player's library: the video list, its filters and sort, and the favourite and delete flags.</summary>
public sealed partial class PlayerForm
{
    // Name first: it is what a row is read out as, and what the eye looks for.
    private const int NameColumn = 0;
    private const int LengthColumn = 1;
    private const int AxesColumn = 2;
    private const int FlagsColumn = 3;

    private const string FavoriteMark = "\u2605";
    private const string DeleteMark = "\u2715";

    /// <summary>How many videos are measured at once. ffprobe is mostly waiting on the disk.</summary>
    private const int DetailParallelism = 4;

    private readonly TextBox _txtFilter = NewFilterTextBox();

    private readonly ComboBox _cboScript = NewFilterCombo("All scripts", "Any script", "Multi-axis", "Single-axis", "No script");
    private readonly ComboBox _cboFlags = NewFilterCombo("All videos", "Favorites", "Flagged for delete", "Not flagged for delete", "Unflagged");
    private readonly NumericUpDown _numMinMinutes = NewMinutes();
    private readonly NumericUpDown _numMaxMinutes = NewMinutes();
    private readonly Button _btnClearFilter = NewButton("Clear");
    private readonly Button _btnDeleteFlagged = NewButton("Delete Flagged...");

    private readonly ListView _lstVideos = new DoubleBufferedListView {
        Dock = DockStyle.Fill,
        View = View.Details,
        HeaderStyle = ColumnHeaderStyle.Clickable,
        FullRowSelect = true,
        MultiSelect = true,
        HideSelection = false,
        BorderStyle = BorderStyle.None,
        OwnerDraw = true,
        ShowItemToolTips = true
    };

    private readonly ContextMenuStrip _listMenu = new() { ShowImageMargin = false };

    private readonly Label _lblLibrary = new() {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Theme.MutedText,
        AutoEllipsis = true
    };

    private readonly PlayerDetailsCache _detailsCache;
    private readonly ConcurrentDictionary<string, VideoDetails> _details = new(StringComparer.OrdinalIgnoreCase);

    private List<PlayerItem> _items = [];

    /// <summary>The saved listing of the folders; loaded on first use, off the UI thread.</summary>
    private LibraryIndex? _index;

    /// <summary>Sizes and times of the listed files, so the details pass need not ask the disk for them.</summary>
    private IReadOnlyDictionary<string, FileStamp>? _files;

    /// <summary>What a scan in progress is doing, for the status line, or null when none is.</summary>
    private string? _scanStatus;

    private int _scanGeneration;
    private readonly CancellationTokenSource _closing = new();
    private List<PlayerItem> _shown = [];
    private readonly ShuffleOrder _shuffle = new();
    private HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _deleteFlags = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _detailScan;
    private volatile bool _detailsDirty;
    private int _detailsRead;
    private long _lastListRefresh;

    /// <summary>Set while the filter controls are being written, so that is not taken as the user filtering.</summary>
    private bool _loadingFilter;

    private PlayerFilter Filter => Settings.Filter;

    private Panel BuildLibraryPanel() {
        _lstVideos.BackColor = Theme.Well;
        _lstVideos.ForeColor = Theme.Text;
        // Sized from the text they hold, so a larger system font does not clip them.
        _lstVideos.Columns.Add("Name", 200);
        _lstVideos.Columns.Add("Length", MeasureColumn("Length \u25BC", "0:00:00"), HorizontalAlignment.Right);
        _lstVideos.Columns.Add("Axes", MeasureColumn("Axes \u25BC", "99"), HorizontalAlignment.Right);
        _lstVideos.Columns.Add(string.Empty, MeasureColumn(FavoriteMark + DeleteMark), HorizontalAlignment.Center);
        _lstVideos.Resize += (_, _) => SizeNameColumn();
        _lstVideos.ItemActivate += (_, _) => PlaySelected();
        _lstVideos.ColumnClick += (_, e) => SortBy(e.Column);
        _lstVideos.DrawColumnHeader += DrawHeader;
        _lstVideos.DrawItem += (_, e) => e.DrawDefault = true;
        _lstVideos.DrawSubItem += (_, e) => e.DrawDefault = true;

        BuildListMenu();

        _txtFilter.TextChanged += (_, _) => FilterChanged();
        _cboScript.SelectedIndexChanged += (_, _) => FilterChanged();
        _cboFlags.SelectedIndexChanged += (_, _) => FilterChanged();
        _numMinMinutes.ValueChanged += (_, _) => FilterChanged();
        _numMaxMinutes.ValueChanged += (_, _) => FilterChanged();

        _btnClearFilter.Click += (_, _) => {
            Settings.Filter = new PlayerFilter { Sort = Filter.Sort, Descending = Filter.Descending };
            LoadFilterControls();
            FillList();
        };

        _btnDeleteFlagged.Click += (_, _) => DeleteFlagged();
        _btnDeleteFlagged.BackColor = Theme.DestructiveAction;
        _btnDeleteFlagged.Enabled = false;

        _toolTip.SetToolTip(_numMinMinutes, "Shortest length shown, in minutes. 0 for no limit.");
        _toolTip.SetToolTip(_numMaxMinutes, "Longest length shown, in minutes. 0 for no limit.");
        _toolTip.SetToolTip(_btnDeleteFlagged, "Sends every video flagged for delete, and the funscripts beside it, to the Recycle Bin.");

        // Two even columns: the search box and Clear, then the two dropdowns, then the length
        // range as one strip. A combo spanning uneven columns draws its field short.
        var filters = new TableLayoutPanel {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0),
            Padding = new Padding(0, 0, 0, 6)
        };

        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var search = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0) };
        search.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        search.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        search.Controls.Add(_txtFilter, 0, 0);
        search.Controls.Add(_btnClearFilter, 1, 0);

        TableLayoutPanel playlists = BuildPlaylistBar();
        filters.Controls.Add(playlists, 0, 0);
        filters.SetColumnSpan(playlists, 2);
        filters.Controls.Add(search, 0, 1);
        filters.SetColumnSpan(search, 2);
        filters.Controls.Add(_cboScript, 0, 2);
        filters.Controls.Add(_cboFlags, 1, 2);

        FlowLayoutPanel length = FlowOf(
            new Label { Text = "Length", AutoSize = true, Margin = new Padding(0, 8, 6, 0) },
            _numMinMinutes,
            new Label { Text = "to", AutoSize = true, Margin = new Padding(6, 8, 6, 0) },
            _numMaxMinutes,
            new Label { Text = "minutes", AutoSize = true, Margin = new Padding(6, 8, 0, 0) });

        filters.Controls.Add(length, 0, 3);
        filters.SetColumnSpan(length, 2);

        var footer = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 4, 0, 0) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_lblLibrary, 0, 0);
        footer.Controls.Add(_btnDeleteFlagged, 1, 0);

        var library = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = Theme.SidePanel };
        library.Controls.Add(_lstVideos);
        library.Controls.Add(filters);
        library.Controls.Add(footer);

        return library;
    }

    private readonly ToolTip _toolTip = new() { AutoPopDelay = 10000, InitialDelay = 400 };

    private static TextBox NewFilterTextBox() => new() {
        Dock = DockStyle.Fill,
        PlaceholderText = "Search names...  (Ctrl+F)",
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        Margin = new Padding(0, 3, 6, 3)
    };

    private static ComboBox NewFilterCombo(params string[] items) {
        var combo = new ComboBox {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Field,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 3, 6, 3)
        };

        combo.Items.AddRange(items);
        combo.SelectedIndex = 0;

        return combo;
    }

    private static NumericUpDown NewMinutes() => new() {
        Minimum = 0,
        Maximum = 600,
        Width = 70,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 3, 0, 3)
    };

    private int MeasureColumn(params string[] samples) =>
        samples.Max(sample => TextRenderer.MeasureText(sample, _lstVideos.Font).Width) + LogicalToDeviceUnits(14);

    private static FlowLayoutPanel FlowOf(params Control[] controls) {
        var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        flow.Controls.AddRange(controls);
        return flow;
    }

    private void SizeNameColumn() {
        int others = _lstVideos.Columns[FlagsColumn].Width + _lstVideos.Columns[LengthColumn].Width + _lstVideos.Columns[AxesColumn].Width;
        _lstVideos.Columns[NameColumn].Width = Math.Max(60, _lstVideos.ClientSize.Width - others - 4);
    }

    /// <summary>The header in the dark palette, with the sorted column marked.</summary>
    private void DrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e) {
        using var background = new SolidBrush(Theme.Toolbar);
        e.Graphics.FillRectangle(background, e.Bounds);

        string text = e.Header?.Text ?? string.Empty;
        // A playlist is in its own order, so no column is sorted.
        if (ActivePlaylist is null && SortOf(e.ColumnIndex) == Filter.Sort && e.ColumnIndex != FlagsColumn) text += Filter.Descending ? " \u25BC" : " \u25B2";

        TextFormatFlags alignment = e.Header?.TextAlign switch {
            HorizontalAlignment.Right => TextFormatFlags.Right,
            HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
            _ => TextFormatFlags.Left
        };

        TextRenderer.DrawText(e.Graphics, text, _lstVideos.Font, Rectangle.Inflate(e.Bounds, -4, 0), Theme.MutedText,
            alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    private static PlayerSort? SortOf(int column) => column switch {
        NameColumn => PlayerSort.Name,
        LengthColumn => PlayerSort.Length,
        AxesColumn => PlayerSort.Axes,
        _ => null
    };

    /// <summary>Sorts by the clicked column; clicking the sorted column again reverses it.</summary>
    private void SortBy(int column) {
        if (SortOf(column) is not { } sort) return;

        if (ActivePlaylist is not null) {
            ShowMessage("A playlist plays in its own order: Alt+Up / Alt+Down moves a video, or shuffle it from the Playlist menu");
            return;
        }

        if (Filter.Sort == sort) {
            Filter.Descending = !Filter.Descending;
        } else {
            Filter.Sort = sort;

            // Longest and most axes first is the useful way round for those.
            Filter.Descending = sort is PlayerSort.Length or PlayerSort.Axes;
        }

        _lstVideos.Invalidate();
        FillList();
    }

    private void BuildListMenu() {
        _listMenu.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors());
        _listMenu.BackColor = Theme.Toolbar;
        _listMenu.ForeColor = Theme.Text;

        var play = new ToolStripMenuItem("Play");
        var favorite = new ToolStripMenuItem("Favorite") { ShortcutKeyDisplayString = "L" };
        var delete = new ToolStripMenuItem("Flag for Delete") { ShortcutKeyDisplayString = "Del" };
        var show = new ToolStripMenuItem("Show in Folder");
        var sortModified = new ToolStripMenuItem("Sort by Date Modified");

        play.Click += (_, _) => PlaySelected();
        favorite.Click += (_, _) => ToggleFlag(SelectedItem, favorite: true);
        delete.Click += (_, _) => ToggleFlag(SelectedItem, favorite: false);
        show.Click += (_, _) => ShowInFolder(SelectedItem);
        sortModified.Click += (_, _) => {
            Filter.Descending = Filter.Sort != PlayerSort.Modified || !Filter.Descending;
            Filter.Sort = PlayerSort.Modified;
            _lstVideos.Invalidate();
            FillList();
        };

        var addToPlaylist = new ToolStripMenuItem("Add to Playlist");
        var removeFromPlaylist = new ToolStripMenuItem("Remove from Playlist");
        var moveUp = new ToolStripMenuItem("Move Up") { ShortcutKeyDisplayString = "Alt+Up" };
        var moveDown = new ToolStripMenuItem("Move Down") { ShortcutKeyDisplayString = "Alt+Down" };
        var playlistSeparator = new ToolStripSeparator();

        removeFromPlaylist.Click += (_, _) => RemoveSelectedFromPlaylist();
        moveUp.Click += (_, _) => MoveInPlaylist(-1);
        moveDown.Click += (_, _) => MoveInPlaylist(1);

        _listMenu.Items.AddRange([play, new ToolStripSeparator(), favorite, delete, new ToolStripSeparator(),
            addToPlaylist, removeFromPlaylist, moveUp, moveDown, playlistSeparator, show, sortModified]);

        _listMenu.Opening += (_, e) => {
            if (SelectedItem is not { } item) {
                e.Cancel = true;
                return;
            }

            bool inPlaylist = ActivePlaylist is not null;
            bool single = _lstVideos.SelectedItems.Count == 1;

            favorite.Checked = _favorites.Contains(item.VideoPath);
            delete.Checked = _deleteFlags.Contains(item.VideoPath);

            FillAddToPlaylistMenu(addToPlaylist);
            removeFromPlaylist.Visible = inPlaylist;
            moveUp.Visible = inPlaylist;
            moveDown.Visible = inPlaylist;
            moveUp.Enabled = single && _shown.IndexOf(item) > 0;
            moveDown.Enabled = single && _shown.IndexOf(item) is var index && index >= 0 && index < _shown.Count - 1;
            sortModified.Visible = !inPlaylist;
        };

        _lstVideos.ContextMenuStrip = _listMenu;
    }

    private PlayerItem? SelectedItem =>
        _lstVideos.SelectedItems.Count > 0 ? _lstVideos.SelectedItems[0].Tag as PlayerItem : null;

    // --- Filter ---

    private void LoadFilterControls() {
        _loadingFilter = true;

        try {
            _favorites = new HashSet<string>(Settings.Favorites, StringComparer.OrdinalIgnoreCase);
            _deleteFlags = new HashSet<string>(Settings.DeleteFlags, StringComparer.OrdinalIgnoreCase);

            _txtFilter.Text = Filter.Text;
            _cboScript.SelectedIndex = (int)Filter.Script;
            _cboFlags.SelectedIndex = (int)Filter.Flags;
            _numMinMinutes.Value = (decimal)Math.Clamp(Filter.MinMinutes ?? 0, 0, 600);
            _numMaxMinutes.Value = (decimal)Math.Clamp(Filter.MaxMinutes ?? 0, 0, 600);
        } finally {
            _loadingFilter = false;
        }
    }

    /// <summary>Copies the controls into the remembered filter.</summary>
    private void SaveFilter() {
        Filter.Text = _txtFilter.Text;
        Filter.Script = (ScriptFilter)Math.Max(0, _cboScript.SelectedIndex);
        Filter.Flags = (FlagFilter)Math.Max(0, _cboFlags.SelectedIndex);
        Filter.MinMinutes = _numMinMinutes.Value > 0 ? (double)_numMinMinutes.Value : null;
        Filter.MaxMinutes = _numMaxMinutes.Value > 0 ? (double)_numMaxMinutes.Value : null;
    }

    private void FilterChanged() {
        if (_loadingFilter) return;

        SaveFilter();
        FillList();
    }

    // --- List ---

    /// <summary>
    /// Shows the library saved last time straight away, then, unless turned off, looks in the
    /// background for folders that changed since.
    /// </summary>
    private async Task OpenLibraryAsync() {
        PlayerSettings settings = Settings.Clone();
        IReadOnlyCollection<string> extensions = _settings().VideoExtensions;

        _scanStatus = "Loading library...";
        UpdateLibraryStatus();

        PlayerLibraryScan? saved;

        try {
            LibraryIndex index = await IndexForAsync(extensions);
            saved = await Task.Run(() => PlayerLibrary.Read(index, settings));
        } finally {
            _scanStatus = null;
        }

        if (IsDisposed) return;

        if (saved is null) {
            // Never scanned, or not every folder has been: list them now.
            await ScanAsync(full: false);
            return;
        }

        ApplyScan(saved);

        if (settings.CheckForChangesOnOpen) await ScanAsync(full: false);
    }

    /// <summary>
    /// Brings the library up to date with the disk. Without <paramref name="full"/>, only folders
    /// whose date moved are listed again, which for an unchanged library is a quick look at each
    /// folder's date; with it, every folder is listed again.
    /// </summary>
    private async Task ScanAsync(bool full) {
        PlayerSettings settings = Settings.Clone();
        IReadOnlyCollection<string> extensions = _settings().VideoExtensions;
        int generation = ++_scanGeneration;
        CancellationToken closing = _closing.Token;

        _scanStatus = full ? "Rescanning every folder..." : _items.Count == 0 ? "Scanning..." : "Checking folders for changes...";
        UpdateLibraryStatus();

        try {
            LibraryIndex index = await IndexForAsync(extensions);

            (PlayerLibraryScan scan, int listed) = await Task.Run(() => {
                PlayerLibraryScan result = PlayerLibrary.Refresh(index, settings, full, closing);
                int folders = index.FoldersListed;
                index.Save();
                return (result, folders);
            }, closing);

            // A later scan, such as a Rescan clicked during the check on open, has the last word.
            if (generation != _scanGeneration || IsDisposed) return;

            ApplyScan(scan);

            if (scan.MissingFolders.Count == 0) {
                ShowMessage(full ? $"Rescanned {listed:N0} folders" : listed == 0 ? "Library is up to date" : $"Updated {listed:N0} changed folder{(listed == 1 ? "" : "s")}");
            }
        } catch (OperationCanceledException) {
            // The window is closing.
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            SetStatus($"Scan failed: {ex.Message}", LogLevel.Error);
        } finally {
            if (generation == _scanGeneration && !IsDisposed) {
                _scanStatus = null;
                UpdateLibraryStatus();
            }
        }
    }

    /// <summary>The saved folder index, loaded once, and loaded again if the video extensions changed in the options.</summary>
    private async Task<LibraryIndex> IndexForAsync(IReadOnlyCollection<string> extensions) {
        if (_index is { } index && index.IsFor(extensions)) return index;

        string path = MergeOptions.ResolvePath(LibraryIndex.DefaultFileName);
        _index = await Task.Run(() => LibraryIndex.Load(path, extensions));

        return _index;
    }

    /// <summary>Puts a scan's videos in the list, keeping what is already known about them.</summary>
    private void ApplyScan(PlayerLibraryScan scan) {
        _items = [.. scan.Items];
        _files = scan.Files;

        // The scan made new items; the one playing is still the one playing.
        if (_current is { } current) _current = _items.FirstOrDefault(item => SamePath(item, current)) ?? current;

        var paths = new HashSet<string>(_items.Select(item => item.VideoPath), StringComparer.OrdinalIgnoreCase);
        foreach (string gone in _details.Keys.Where(path => !paths.Contains(path)).ToList()) _details.TryRemove(gone, out _);

        FillList();

        if (scan.MissingFolders.Count > 0) ShowMessage($"Not found: {string.Join(", ", scan.MissingFolders)}");

        StartDetailScan();
    }

    private static bool SamePath(PlayerItem a, PlayerItem b) => string.Equals(a.VideoPath, b.VideoPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Rebuilds the rows from the filter, keeping the selection and the scroll position.</summary>
    private void FillList() {
        PlayerItem? focused = _lstVideos.FocusedItem?.Tag as PlayerItem ?? SelectedItem;
        var selected = new HashSet<string>(SelectedPaths(), StringComparer.OrdinalIgnoreCase);
        int top = _lstVideos.TopItem?.Index ?? 0;

        _shown = ActivePlaylist is { } playlist
            ? [.. playlist.ItemsOf(_items).Where(item => Filter.Matches(item, DetailsOf(item), _favorites.Contains(item.VideoPath), _deleteFlags.Contains(item.VideoPath)))]
            : Filter.Apply(_items, DetailsOf, item => _favorites.Contains(item.VideoPath), item => _deleteFlags.Contains(item.VideoPath));

        _lstVideos.BeginUpdate();
        _lstVideos.Items.Clear();

        foreach (PlayerItem item in _shown) {
            ListViewItem row = RowFor(item);
            _lstVideos.Items.Add(row);

            if (selected.Contains(item.VideoPath)) row.Selected = true;
            if (focused is not null && SamePath(item, focused)) row.Focused = true;
        }

        _lstVideos.EndUpdate();

        // Only now: the list does not scroll while its updates are held back.
        if (_lstVideos.Items.Count > 0) _lstVideos.TopItem = _lstVideos.Items[Math.Min(top, _lstVideos.Items.Count - 1)];

        _lastListRefresh = Environment.TickCount64;

        UpdateLibraryStatus();
    }

    private ListViewItem RowFor(PlayerItem item) {
        VideoDetails? details = DetailsOf(item);
        bool favorite = _favorites.Contains(item.VideoPath);
        bool delete = _deleteFlags.Contains(item.VideoPath);
        int axes = PlayerFilter.AxisCountOf(item, details);

        string length = details is null ? "..." : details.DurationMs is { } ms ? Format(ms) : "?";

        var row = new ListViewItem([item.Name, length, axes == 0 ? "-" : axes.ToString(), (favorite ? FavoriteMark : "") + (delete ? DeleteMark : "")]) {
            Tag = item,
            ToolTipText = item.VideoPath,
            UseItemStyleForSubItems = false
        };

        Color text = delete ? Theme.MissingValue : item == _current ? Theme.Link : Theme.Text;
        row.ForeColor = text;
        row.SubItems[NameColumn].ForeColor = text;
        row.SubItems[FlagsColumn].ForeColor = delete ? Theme.MissingValue : Color.Gold;
        row.SubItems[LengthColumn].ForeColor = details is null ? Theme.MutedText : text;
        row.SubItems[AxesColumn].ForeColor = axes > 1 ? Color.LimeGreen : axes == 0 ? Theme.MutedText : text;

        return row;
    }

    private VideoDetails? DetailsOf(PlayerItem item) => _details.GetValueOrDefault(item.VideoPath);

    private void UpdateLibraryStatus() {
        int scripted = _items.Count(item => item.Scene is not null);
        string scanning = _scanStatus is null ? string.Empty : $" \u00B7 {_scanStatus}";
        string reading = _detailScan is not null && _detailsRead < _items.Count ? $" \u00B7 reading {_detailsRead:N0}/{_items.Count:N0}" : string.Empty;
        string shown = Filter.IsActive ? $"{_shown.Count:N0} of {_items.Count:N0} shown" : $"{_items.Count:N0} videos";

        _lblLibrary.ForeColor = Theme.MutedText;
        _lblLibrary.Text = ActivePlaylist is { } playlist
            ? PlaylistStatus(playlist) + scanning + reading
            : $"{shown}, {scripted:N0} scripted{scanning}{reading}";

        _btnDeleteFlagged.Text = _deleteFlags.Count > 0 ? $"Delete Flagged ({_deleteFlags.Count})..." : "Delete Flagged...";
        _btnDeleteFlagged.Enabled = _deleteFlags.Count > 0;
    }

    private void PlaySelected() {
        if (SelectedItem is { } item) Play(item);
    }

    private void PlayRelative(int step) {
        if (_shown.Count == 0) return;

        if ((Settings.Shuffle ? NextShuffled(step) : NextInOrder(step)) is not { } next) {
            if (step > 0) StopPlayback();
            return;
        }

        PlayerItem item = _shown[next];
        Play(item);

        // Play rebuilds the list, and details read since may have moved the video or filtered it out.
        int row = _shown.FindIndex(shown => SamePath(shown, item));
        if (row < 0) return;

        _lstVideos.SelectedItems.Clear();
        _lstVideos.Items[row].Selected = true;
        _lstVideos.Items[row].EnsureVisible();
    }

    // Videos deleted or moved since the last scan are passed over by both, not stopped at.

    private int? NextInOrder(int step) {
        int index = _current is null ? -1 : _shown.IndexOf(_current);
        bool repeat = ActivePlaylist is not null && Settings.RepeatPlaylist;

        return PlayOrder.Next(index, _shown.Count, step, repeat, i => File.Exists(_shown[i].VideoPath));
    }

    /// <summary>The library shuffles on without end; a playlist ends once all of it has played, unless it repeats.</summary>
    private int? NextShuffled(int step) {
        string[] shown = [.. _shown.Select(item => item.VideoPath)];

        string? path = step > 0
            ? _shuffle.Next(shown, ActivePlaylist is null || Settings.RepeatPlaylist, File.Exists)
            : _shuffle.Previous(shown, File.Exists);

        return path is null ? null : Array.FindIndex(shown, video => string.Equals(video, path, StringComparison.OrdinalIgnoreCase));
    }

    private void ShowInFolder(PlayerItem? item) {
        if (item is null || !File.Exists(item.VideoPath)) return;

        try {
            using Process? process = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.VideoPath}\""));
        } catch (System.ComponentModel.Win32Exception ex) {
            SetStatus($"Could not open the folder: {ex.Message}", LogLevel.Warning);
        }
    }

    // --- Details: length and axes, read in the background ---

    private void StartDetailScan() {
        CancelDetailScan();

        var scan = new CancellationTokenSource();
        _detailScan = scan;
        _detailsRead = 0;

        List<PlayerItem> items = [.. _items];
        IReadOnlyDictionary<string, FileStamp>? listed = _files;
        IMediaProbe probe = new FFprobe(ProcessRunner.Default, MergeOptions.FromSettings(_settings()).FfprobePath);

        _ = Task.Run(async () => {
            try {
                await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = DetailParallelism, CancellationToken = scan.Token },
                    async (item, token) => {
                        try {
                            string stamp = PlayerDetailsCache.StampOf(item, listed);
                            VideoDetails details = _detailsCache.Get(item, stamp)
                                ?? await PlayerDetailsCache.ReadAsync(item, probe, token, _detailsCache.KnownDuration(item, stamp));

                            _detailsCache.Set(item, stamp, details);
                            _details[item.VideoPath] = details;
                        } catch (Exception ex) when (ex is not OperationCanceledException) {
                            // One bad file must not stop the rest. Shown as unknown, and not cached.
                            CrashLog.Write("Reading details of a video", ex);
                            _details[item.VideoPath] = new VideoDetails(null, PlayerFilter.AxisCountOf(item, null), DateTime.MinValue);
                        }

                        Interlocked.Increment(ref _detailsRead);
                        _detailsDirty = true;
                    });

                _detailsCache.Save(items);
            } catch (OperationCanceledException) {
                // A rescan replaced this one, or the window is closing.
            }

            OnUi(() => {
                if (_detailScan == scan) {
                    _detailScan = null;
                    scan.Dispose();
                }

                FillList();
            });
        });
    }

    private void CancelDetailScan() {
        _detailScan?.Cancel();
        _detailScan = null;
    }

    /// <summary>
    /// Folds newly read details into the list, at most twice a second: a refresh per video
    /// would make a large library flicker for as long as the scan runs.
    /// </summary>
    private void RefreshListIfDetailsChanged() {
        if (!_detailsDirty || Environment.TickCount64 - _lastListRefresh < 500) return;

        _detailsDirty = false;

        // Rebuilding the rows would close an open menu and drop a half-typed edit's focus.
        if (_listMenu.Visible) return;

        FillList();
    }

    // --- Flags ---

    /// <summary>The video a flag hotkey means: the one playing, or else the one selected.</summary>
    private PlayerItem? FlagTarget => _current ?? SelectedItem;

    private void ToggleFlag(PlayerItem? item, bool favorite) {
        if (item is null) return;

        HashSet<string> flags = favorite ? _favorites : _deleteFlags;
        bool on = flags.Add(item.VideoPath) || !flags.Remove(item.VideoPath);

        Settings.Favorites = [.. _favorites];
        Settings.DeleteFlags = [.. _deleteFlags];
        _saveSettings();

        ShowMessage(favorite
            ? on ? $"{FavoriteMark} Favorite: {item.Name}" : $"Not a favorite: {item.Name}"
            : on ? $"{DeleteMark} Flagged for delete: {item.Name}" : $"Delete flag removed: {item.Name}");

        FillList();
    }

    /// <summary>
    /// Sends every video flagged for delete to the Recycle Bin, with the funscripts that sit
    /// beside it. Scripts kept in the funscript folders are left alone: a library folder may
    /// be shared with other tools.
    /// </summary>
    private void DeleteFlagged() {
        List<PlayerItem> doomed = [.. _items.Where(item => _deleteFlags.Contains(item.VideoPath) && File.Exists(item.VideoPath))];

        // Flags for videos that have gone already, by hand or from another folder, just lapse.
        _deleteFlags.RemoveWhere(path => !File.Exists(path));

        if (doomed.Count == 0) {
            Settings.DeleteFlags = [.. _deleteFlags];
            UpdateLibraryStatus();
            return;
        }

        List<string> scripts = [.. doomed.SelectMany(CompanionScripts)];
        long bytes = doomed.Sum(item => new FileInfo(item.VideoPath).Length);

        string list = string.Join("\n", doomed.Take(15).Select(item => "  " + item.Name)) + (doomed.Count > 15 ? $"\n  ...and {doomed.Count - 15} more" : string.Empty);

        DialogResult answer = MessageBox.Show(this,
            $"Send {doomed.Count} video{(doomed.Count == 1 ? "" : "s")} ({bytes / 1024.0 / 1024 / 1024:0.0} GB)"
            + (scripts.Count > 0 ? $" and the {scripts.Count} funscript{(scripts.Count == 1 ? "" : "s")} beside them" : string.Empty)
            + $" to the Recycle Bin?\n\n{list}",
            "Delete Flagged Videos",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.OK) return;

        // VLC holds the file open while it plays.
        if (_current is { } playing && doomed.Contains(playing)) {
            StopPlayback();
            _current = null;
        }

        var failures = new List<string>();
        int deleted = 0;

        foreach (PlayerItem item in doomed) {
            try {
                FileSystem.DeleteFile(item.VideoPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);

                foreach (string script in CompanionScripts(item)) {
                    if (File.Exists(script)) FileSystem.DeleteFile(script, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                }

                _deleteFlags.Remove(item.VideoPath);
                _favorites.Remove(item.VideoPath);
                _items.Remove(item);
                deleted++;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) {
                failures.Add($"{item.Name}: {ex.Message}");
            }
        }

        RemoveFromPlaylists(doomed.Where(item => !File.Exists(item.VideoPath)).Select(item => item.VideoPath));

        Settings.Favorites = [.. _favorites];
        Settings.DeleteFlags = [.. _deleteFlags];
        _saveSettings();
        FillList();

        if (failures.Count > 0) {
            MessageBox.Show(this, "Could not delete:\n\n" + string.Join("\n", failures), "Delete Flagged Videos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        ShowMessage($"Sent {deleted} video{(deleted == 1 ? "" : "s")} to the Recycle Bin.");
    }

    /// <summary>The video's funscripts that sit in its own folder.</summary>
    private static IEnumerable<string> CompanionScripts(PlayerItem item) {
        if (item.Scene is not { } scene) return [];

        string? folder = Path.GetDirectoryName(item.VideoPath);

        return scene.SiblingScriptPaths.Prepend(scene.MainScriptPath).OfType<string>()
            .Where(script => string.Equals(Path.GetDirectoryName(script), folder, StringComparison.OrdinalIgnoreCase));
    }
}
