using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// The player's playlists: picking one to show in the list instead of the whole library,
/// adding and removing videos, and putting them in order.
/// </summary>
/// <remarks>
/// A playlist shown in the list plays in its own order, so Next, Previous and the move to the
/// next video when one ends follow it. The library's filters still apply on top, so a search
/// narrows a playlist as it does the library; the column sort does not.
/// </remarks>
public sealed partial class PlayerForm
{
    private const string AllVideos = "All videos";

    private readonly ComboBox _cboPlaylist = NewFilterCombo(AllVideos);
    private readonly Button _btnPlaylist = NewButton("Playlist \u25BE");
    private readonly ContextMenuStrip _playlistMenu = new() { ShowImageMargin = false };

    /// <summary>Set while the playlist picker is being filled, so that is not taken as the user picking one.</summary>
    private bool _loadingPlaylists;

    /// <summary>The playlist the list shows, or null for the whole library.</summary>
    private Playlist? ActivePlaylist => Settings.FindPlaylist(Settings.ActivePlaylist);

    private TableLayoutPanel BuildPlaylistBar() {
        var bar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0) };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.Controls.Add(_cboPlaylist, 0, 0);
        bar.Controls.Add(_btnPlaylist, 1, 0);

        _cboPlaylist.SelectedIndexChanged += (_, _) => {
            if (_loadingPlaylists) return;

            Settings.ActivePlaylist = _cboPlaylist.SelectedIndex > 0 ? (string)_cboPlaylist.SelectedItem! : string.Empty;
            _saveSettings();
            _lstVideos.Invalidate();
            FillList();
        };

        _toolTip.SetToolTip(_cboPlaylist, "Show the whole library, or one playlist in its own order.");
        _toolTip.SetToolTip(_btnPlaylist, "Make, rename, shuffle or delete playlists.");

        BuildPlaylistMenu();
        _btnPlaylist.Click += (_, _) => _playlistMenu.Show(_btnPlaylist, new Point(0, _btnPlaylist.Height));

        return bar;
    }

    private void BuildPlaylistMenu() {
        Theme.StyleMenu(_playlistMenu);

        var create = new ToolStripMenuItem("New Playlist...");
        var fromShown = new ToolStripMenuItem("New Playlist from Shown Videos...");
        var rename = new ToolStripMenuItem("Rename...");
        var shuffle = new ToolStripMenuItem("Shuffle Order");
        var repeat = new ToolStripMenuItem("Repeat Playlist") { CheckOnClick = true };
        var merge = new ToolStripMenuItem("Merge This Playlist");
        var delete = new ToolStripMenuItem("Delete Playlist...");

        create.Click += (_, _) => CreatePlaylist([]);
        fromShown.Click += (_, _) => CreatePlaylist(_shown.Select(item => item.VideoPath));
        rename.Click += (_, _) => RenamePlaylist();
        shuffle.Click += (_, _) => ShufflePlaylist();
        repeat.CheckedChanged += (_, _) => {
            Settings.RepeatPlaylist = repeat.Checked;
            _saveSettings();
        };
        merge.Click += (_, _) => MergePlaylist();
        delete.Click += (_, _) => DeletePlaylist();

        _playlistMenu.Items.AddRange([create, fromShown, new ToolStripSeparator(), rename, shuffle, repeat, new ToolStripSeparator(), merge, new ToolStripSeparator(), delete]);

        _playlistMenu.Opening += (_, _) => {
            bool active = ActivePlaylist is not null;
            fromShown.Enabled = _shown.Count > 0;
            rename.Enabled = active;
            shuffle.Enabled = active && ActivePlaylist!.Videos.Count > 1;
            merge.Enabled = active && ActivePlaylist!.Videos.Count > 0;
            delete.Enabled = active;
            repeat.Checked = Settings.RepeatPlaylist;
        };
    }

    /// <summary>Fills the playlist picker from the settings and selects the active playlist.</summary>
    private void LoadPlaylists() {
        _loadingPlaylists = true;

        try {
            _cboPlaylist.BeginUpdate();
            _cboPlaylist.Items.Clear();
            _cboPlaylist.Items.Add(AllVideos);

            foreach (Playlist playlist in Settings.Playlists) _cboPlaylist.Items.Add(playlist.Name);

            int index = ActivePlaylist is { } active ? Settings.Playlists.IndexOf(active) + 1 : 0;
            _cboPlaylist.SelectedIndex = index;
            _cboPlaylist.EndUpdate();
        } finally {
            _loadingPlaylists = false;
        }
    }

    /// <summary>Shows <paramref name="playlist"/> in the list, or the whole library for null.</summary>
    private void ShowPlaylist(Playlist? playlist) {
        Settings.ActivePlaylist = playlist?.Name ?? string.Empty;
        _saveSettings();
        LoadPlaylists();
        _lstVideos.Invalidate();
        FillList();
    }

    // --- Making and changing playlists ---

    private void CreatePlaylist(IEnumerable<string> videos, bool show = true) {
        if (AskPlaylistName("New Playlist", string.Empty) is not { } name) return;

        var playlist = new Playlist { Name = name };
        int added = playlist.Add(videos);

        Settings.Playlists.Add(playlist);

        if (show) {
            ShowPlaylist(playlist);
        } else {
            _saveSettings();
            LoadPlaylists();
        }

        ShowMessage(added > 0 ? $"Playlist {name}: {Videos(added)}" : $"Playlist {name} made. Right-click videos to add them.");
    }

    private void RenamePlaylist() {
        if (ActivePlaylist is not { } playlist) return;
        if (AskPlaylistName("Rename Playlist", playlist.Name, except: playlist) is not { } name) return;

        playlist.Name = name;
        ShowPlaylist(playlist);
    }

    private void ShufflePlaylist() {
        if (ActivePlaylist is not { } playlist) return;

        playlist.Shuffle(Random.Shared);
        _saveSettings();
        FillList();
        ShowMessage($"Shuffled {playlist.Name}");
    }

    private void DeletePlaylist() {
        if (ActivePlaylist is not { } playlist) return;

        DialogResult answer = MessageBox.Show(this,
            $"Delete the playlist {playlist.Name}? Its {Videos(playlist.Videos.Count)} stay where they are.",
            "Delete Playlist", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.OK) return;

        Settings.Playlists.Remove(playlist);
        ShowPlaylist(null);
        ShowMessage($"Deleted playlist {playlist.Name}");
    }

    /// <summary>Adds the selected videos to <paramref name="playlist"/>, at the end.</summary>
    private void AddSelectedTo(Playlist playlist) {
        List<string> paths = SelectedPaths();
        if (paths.Count == 0) return;

        int added = playlist.Add(paths);
        _saveSettings();

        ShowMessage(added == 0
            ? $"Already in {playlist.Name}"
            : $"Added {Videos(added)} to {playlist.Name}" + (added < paths.Count ? $" ({paths.Count - added} already there)" : string.Empty));

        if (playlist == ActivePlaylist) FillList();
    }

    private void RemoveSelectedFromPlaylist() {
        if (ActivePlaylist is not { } playlist) return;

        int removed = playlist.Remove(SelectedPaths());
        if (removed == 0) return;

        _saveSettings();
        FillList();
        ShowMessage($"Removed {Videos(removed)} from {playlist.Name}");
    }

    /// <summary>
    /// Moves the selected video one place up or down the list as shown, so with a filter on it
    /// passes the next video still on show rather than one hidden by the filter.
    /// </summary>
    private void MoveInPlaylist(int step) {
        if (ActivePlaylist is not { } playlist) {
            ShowMessage("Pick a playlist to put videos in order");
            return;
        }

        if (SelectedItem is not { } item) return;

        int index = _shown.IndexOf(item);
        int target = index + step;
        if (index < 0 || target < 0 || target >= _shown.Count) return;

        if (!playlist.Swap(item.VideoPath, _shown[target].VideoPath)) return;

        _saveSettings();
        FillList();

        // FillList keeps the selection; keep the moved row in view as well.
        if (_lstVideos.SelectedItems.Count > 0) _lstVideos.SelectedItems[0].EnsureVisible();
    }

    /// <summary>The menu's "Add to Playlist" submenu: every playlist but the one shown, and a new one.</summary>
    private void FillAddToPlaylistMenu(ToolStripMenuItem menu) {
        menu.DropDownItems.Clear();

        foreach (Playlist playlist in Settings.Playlists.Where(playlist => playlist != ActivePlaylist)) {
            var item = new ToolStripMenuItem(playlist.Name);
            item.Click += (_, _) => AddSelectedTo(playlist);
            menu.DropDownItems.Add(item);
        }

        if (menu.DropDownItems.Count > 0) menu.DropDownItems.Add(new ToolStripSeparator());

        var create = new ToolStripMenuItem("New Playlist...");
        create.Click += (_, _) => CreatePlaylist(SelectedPaths(), show: false);
        menu.DropDownItems.Add(create);
    }

    private List<string> SelectedPaths() =>
        [.. _lstVideos.SelectedItems.Cast<ListViewItem>().Select(row => row.Tag).OfType<PlayerItem>().Select(item => item.VideoPath)];

    /// <summary>Takes deleted videos out of every playlist.</summary>
    private void RemoveFromPlaylists(IEnumerable<string> paths) {
        List<string> gone = [.. paths];
        foreach (Playlist playlist in Settings.Playlists) playlist.Remove(gone);
    }

    /// <summary>
    /// The status line for a playlist: how many videos, how many a filter hides or the library
    /// cannot find, and how long it runs, once the lengths are read.
    /// </summary>
    private string PlaylistStatus(Playlist playlist) {
        List<PlayerItem> found = playlist.ItemsOf(_items);
        int missing = playlist.Videos.Count - found.Count;
        int hidden = found.Count - _shown.Count;

        long totalMs = 0;
        bool allKnown = true;

        foreach (PlayerItem item in _shown) {
            if (DetailsOf(item)?.DurationMs is { } ms) totalMs += ms;
            else allKnown = false;
        }

        string text = Videos(_shown.Count);
        if (_shown.Count > 0 && totalMs > 0) text += $", {(allKnown ? "" : "over ")}{Format(totalMs)}";
        if (hidden > 0) text += $" \u00B7 {hidden:N0} hidden by the filter";
        if (missing > 0) text += $" \u00B7 {missing:N0} not in the library";

        return text;
    }

    private static string Videos(int count) => $"{count:N0} video{(count == 1 ? "" : "s")}";

    /// <summary>
    /// Asks for a playlist name. Returns null if cancelled; a blank name or one another
    /// playlist has is asked for again.
    /// </summary>
    private string? AskPlaylistName(string title, string current, Playlist? except = null) {
        string text = current;

        while (true) {
            if (PromptForText(title, "Playlist name:", text) is not { } entered) return null;

            text = entered.Trim();

            if (text.Length == 0) continue;

            if (Settings.FindPlaylist(text) is { } taken && taken != except) {
                MessageBox.Show(this, $"There is already a playlist called {taken.Name}.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                continue;
            }

            return text;
        }
    }

    private string? PromptForText(string title, string label, string text) {
        using var dialog = new Form {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12),
            BackColor = Theme.Window,
            ForeColor = Theme.Text
        };

        var input = new TextBox {
            Text = text,
            Width = LogicalToDeviceUnits(320),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Field,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 0, 10)
        };

        Button ok = NewButton("OK");
        Button cancel = NewButton("Cancel");
        ok.DialogResult = DialogResult.OK;
        ok.BackColor = Theme.PrimaryAction;
        cancel.DialogResult = DialogResult.Cancel;

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0) };
        buttons.Controls.AddRange([cancel, ok]);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0) });
        layout.Controls.Add(input);
        layout.Controls.Add(buttons);

        dialog.Controls.Add(layout);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => {
            input.Focus();
            input.SelectAll();
        };

        return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
    }
}
