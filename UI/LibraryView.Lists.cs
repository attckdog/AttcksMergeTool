using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>The library's menus, and what they do with playlists and tags.</summary>
/// <remarks>
/// A playlist is shown and plays in its own order. The search and filters still apply on top, so
/// they narrow a playlist as they do the library.
/// </remarks>
public sealed partial class LibraryView
{
    private readonly ContextMenuStrip _listMenu = new() { ShowImageMargin = false };

    /// <summary>Whether something changed while the menu was open, which the rows have still to take up.</summary>
    private bool _reloadAfterMenu;

    private void BuildListMenu() {
        Theme.StyleMenu(_listMenu);

        var play = new ToolStripMenuItem("Play") { ShortcutKeyDisplayString = "Enter" };
        var script = new ToolStripMenuItem("Script");
        var favorite = new ToolStripMenuItem("Favorite") { ShortcutKeyDisplayString = "L" };
        var delete = new ToolStripMenuItem("Flag for Delete") { ShortcutKeyDisplayString = "Del" };
        var addTo = new ToolStripMenuItem("Add to Playlist");
        var tags = new ToolStripMenuItem("Tags");
        var remove = new ToolStripMenuItem("Remove from Playlist");
        var moveUp = new ToolStripMenuItem("Move Up") { ShortcutKeyDisplayString = "Alt+Up" };
        var moveDown = new ToolStripMenuItem("Move Down") { ShortcutKeyDisplayString = "Alt+Down" };
        var author = new ToolStripMenuItem("More by");
        var export = new ToolStripMenuItem("Export Learned Motion...");
        var show = new ToolStripMenuItem("Show in Folder");

        play.Click += (_, _) => PlaySelected();
        favorite.Click += (_, _) => ToggleFlag(favorite: true);
        delete.Click += (_, _) => ToggleFlag(favorite: false);
        remove.Click += (_, _) => RemoveSelectedFromPlaylist();
        moveUp.Click += (_, _) => MoveInPlaylist(-1);
        moveDown.Click += (_, _) => MoveInPlaylist(1);
        export.Click += async (_, _) => await ExportLearnedMotionAsync();
        show.Click += (_, _) => {
            if (SelectedItem is { } item) ShowInFolder(item);
        };

        _listMenu.Items.AddRange([play, script, new ToolStripSeparator(), favorite, delete, new ToolStripSeparator(),
            addTo, tags, remove, moveUp, moveDown, new ToolStripSeparator(), author, export, show]);

        _listMenu.Opening += (_, e) => {
            if (SelectedItem is not { } item) {
                e.Cancel = true;
                return;
            }

            List<PlayerItem> items = SelectedItems();
            bool single = items.Count == 1;
            bool inPlaylist = ActivePlaylist is not null;
            int row = _shown.IndexOf(item);

            favorite.Checked = items.All(_library.IsFavorite);
            delete.Checked = items.All(_library.IsFlagged);
            favorite.Text = favorite.Checked ? "Remove from Favorites" : "Favorite";
            delete.Text = delete.Checked ? "Remove Delete Flag" : "Flag for Delete";

            script.Enabled = single;
            _scripts.FillMenu(script.DropDownItems, item);
            addTo.DropDownItems.Clear();
            FillAddToPlaylistMenu(addTo.DropDownItems);
            tags.DropDownItems.Clear();
            FillTagMenu(tags.DropDownItems);

            remove.Visible = moveUp.Visible = moveDown.Visible = inPlaylist;
            moveUp.Enabled = single && row > 0;
            moveDown.Enabled = single && row < _shown.Count - 1;
            export.Enabled = !_exporting;

            author.DropDownItems.Clear();
            foreach (string name in _library.AuthorsOf(item)) {
                var entry = new ToolStripMenuItem(ScriptPicker.Escaped(name));
                entry.Click += (_, _) => Show(new LibraryCategory(LibraryCategoryKind.Author, name));
                author.DropDownItems.Add(entry);
            }
            author.Visible = single && author.DropDownItems.Count > 0;
        };

        // Posted, because it still counts as open while it says it has closed.
        _listMenu.Closed += (_, _) => BeginInvoke(() => {
            if (!_reloadAfterMenu) return;

            _reloadAfterMenu = false;
            Reload();
        });

        _list.ContextMenuStrip = _listMenu;
    }

    /// <summary>Every playlist but the one shown, and a new one.</summary>
    private void FillAddToPlaylistMenu(ToolStripItemCollection items) {
        foreach (Playlist playlist in Settings.Playlists.Where(playlist => playlist != ActivePlaylist)) {
            var item = new ToolStripMenuItem(ScriptPicker.Escaped(playlist.Name));
            item.Click += (_, _) => AddSelectedTo(playlist);
            items.Add(item);
        }

        if (items.Count > 0) items.Add(new ToolStripSeparator());

        var create = new ToolStripMenuItem("New Playlist...");
        create.Click += (_, _) => CreatePlaylist(SelectedPaths(), show: false);
        items.Add(create);
    }

    /// <summary>Every tag, marked if all the selected videos have it, and a new one.</summary>
    private void FillTagMenu(ToolStripItemCollection items) {
        List<string> paths = SelectedPaths();

        foreach (Playlist tag in Settings.Tags.OrderBy(tag => tag.Name, StringComparer.CurrentCultureIgnoreCase)) {
            var tagged = new HashSet<string>(tag.Videos, StringComparer.OrdinalIgnoreCase);
            bool all = paths.All(tagged.Contains);

            // Said in words: these menus have no margin for a tick.
            var item = new ToolStripMenuItem($"{(all ? "\u2713 " : "    ")}{ScriptPicker.Escaped(tag.Name)}");
            item.Click += (_, _) => {
                int changed = all ? tag.Remove(paths) : tag.Add(paths);
                _library.Edited();
                ShowMessage(all ? $"Took {tag.Name} off {Videos(changed)}" : $"Tagged {Videos(changed)} {tag.Name}");
            };
            items.Add(item);
        }

        if (items.Count > 0) items.Add(new ToolStripSeparator());

        var create = new ToolStripMenuItem("New Tag...");
        create.Click += (_, _) => CreateTag(paths, show: false);
        items.Add(create);
    }

    private void ShowCategoryMenu(LibraryCategory category, Point at) {
        if (category.Kind is not (LibraryCategoryKind.Playlist or LibraryCategoryKind.Tag)) return;

        _popup.Items.Clear();
        FillCategoryMenu(_popup.Items, category);
        _popup.Show(_categories, at);
    }

    private void FillCategoryMenu(ToolStripItemCollection items, LibraryCategory category) {
        void Entry(string text, Action act, bool enabled = true) {
            var item = new ToolStripMenuItem(text) { Enabled = enabled };
            item.Click += (_, _) => act();
            items.Add(item);
        }

        if (category.Kind == LibraryCategoryKind.Tag && Settings.FindTag(category.Name) is { } tag) {
            Entry("Rename Tag...", () => Rename(tag, category.Kind));
            Entry("Delete Tag...", () => DeleteList(tag, category.Kind));
        } else if (Settings.FindPlaylist(category.Name) is { } playlist) {
            Entry("Merge This Playlist", () => MergePlaylist(playlist), playlist.Videos.Count > 0);
            items.Add(new ToolStripSeparator());
            Entry("Shuffle Order", () => ShufflePlaylist(playlist), playlist.Videos.Count > 1);
            Entry(Settings.RepeatPlaylist ? "Stop Repeating Playlists" : "Repeat Playlists", () => {
                Settings.RepeatPlaylist = !Settings.RepeatPlaylist;
                _saveSettings();
                ShowMessage(Settings.RepeatPlaylist ? "Playlists start again once they end" : "Playlists stop once they end");
            });
            items.Add(new ToolStripSeparator());
            Entry("Rename Playlist...", () => Rename(playlist, category.Kind));
            Entry("Delete Playlist...", () => DeleteList(playlist, category.Kind));
        }
    }

    // --- Making and changing playlists and tags ---

    private void CreatePlaylist(IReadOnlyList<string> videos, bool show) => Create(LibraryCategoryKind.Playlist, videos, show);

    private void CreateTag(IReadOnlyList<string> videos, bool show) => Create(LibraryCategoryKind.Tag, videos, show);

    private void Create(LibraryCategoryKind kind, IReadOnlyList<string> videos, bool show) {
        if (AskName(kind, $"New {WordFor(kind)}", string.Empty) is not { } name) return;

        var list = new Playlist { Name = name };
        list.Add(videos);
        ListsOf(kind).Add(list);

        if (show) Settings.Category = new LibraryCategory(kind, name);
        _library.Edited();

        ShowMessage(videos.Count > 0 ? $"{WordFor(kind)} {name}: {Videos(videos.Count)}" : $"{WordFor(kind)} {name} made");
    }

    private void Rename(Playlist list, LibraryCategoryKind kind) {
        if (AskName(kind, $"Rename {WordFor(kind)}", list.Name, except: list) is not { } name) return;

        bool shown = Category.Is(new LibraryCategory(kind, list.Name));
        list.Name = name;
        if (shown) Settings.Category = new LibraryCategory(kind, name);

        _library.Edited();
    }

    private void DeleteList(Playlist list, LibraryCategoryKind kind) {
        string word = WordFor(kind);

        DialogResult answer = MessageBox.Show(this,
            $"Delete the {word.ToLowerInvariant()} {list.Name}? Its {Videos(list.Videos.Count)} stay where they are.",
            $"Delete {word}", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.OK) return;

        ListsOf(kind).Remove(list);
        _library.Edited();
        ShowMessage($"Deleted {word.ToLowerInvariant()} {list.Name}");
    }

    private List<Playlist> ListsOf(LibraryCategoryKind kind) => kind == LibraryCategoryKind.Tag ? Settings.Tags : Settings.Playlists;

    private static string WordFor(LibraryCategoryKind kind) => kind == LibraryCategoryKind.Tag ? "Tag" : "Playlist";

    private string? AskName(LibraryCategoryKind kind, string title, string current, Playlist? except = null) =>
        TextPrompt.AskName(this, title, $"{WordFor(kind)} name:", current,
            name => ListsOf(kind).Any(list => list != except && string.Equals(list.Name, name, StringComparison.OrdinalIgnoreCase)));

    private void ShufflePlaylist(Playlist playlist) {
        playlist.Shuffle(Random.Shared);
        _library.Edited();
        ShowMessage($"Shuffled {playlist.Name}");
    }

    /// <summary>Adds the selected videos to <paramref name="playlist"/>, at the end.</summary>
    private void AddSelectedTo(Playlist playlist) {
        List<string> paths = SelectedPaths();
        if (paths.Count == 0) return;

        int added = playlist.Add(paths);
        _library.Edited();

        ShowMessage(added == 0
            ? $"Already in {playlist.Name}"
            : $"Added {Videos(added)} to {playlist.Name}" + (added < paths.Count ? $" ({paths.Count - added} already there)" : string.Empty));
    }

    private void RemoveSelectedFromPlaylist() {
        if (ActivePlaylist is not { } playlist) return;

        int removed = playlist.Remove(SelectedPaths());
        if (removed == 0) return;

        _library.Edited();
        ShowMessage($"Removed {Videos(removed)} from {playlist.Name}");
    }

    /// <summary>
    /// Moves the selected video one place up or down the list as shown, so with a filter on it
    /// passes the next video still on show rather than one hidden by the filter.
    /// </summary>
    private void MoveInPlaylist(int step) {
        if (ActivePlaylist is not { } playlist) {
            ShowMessage("Pick a playlist to put its videos in order");
            return;
        }

        if (SelectedItem is not { } item) return;

        int target = _shown.IndexOf(item) + step;
        if (target < 0 || target >= _shown.Count) return;
        if (!playlist.Swap(item.VideoPath, _shown[target].VideoPath)) return;

        _library.Edited();
        SelectOnly(target);
    }

    private List<string> SelectedPaths() => [.. SelectedItems().Select(item => item.VideoPath)];

    private static string Videos(int count) => $"{count:N0} video{(count == 1 ? "" : "s")}";
}
