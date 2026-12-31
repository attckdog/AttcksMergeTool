using System.Text;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>The pages of <see cref="ToolsView"/>, in the order of its tabs.</summary>
public enum ToolPage
{
    Merge,
    BulkOperations,
    SortVideos,
    ScriptViewer
}

/// <summary>
/// The jobs that work on files: merging, bulk operations, sorting and looking into scripts. Each
/// is a page, picked from the tabs along the top.
/// </summary>
/// <remarks>
/// A tool's fields are remembered in <see cref="AppSettings"/> by <see cref="CommitSettings"/>,
/// so the caller should call that before saving the settings.
/// </remarks>
public sealed class ToolsView : UserControl
{
    private const int CaptionWidth = 170;

    private readonly Func<AppSettings> _getSettings;
    private readonly Action _saveSettings;

    /// <summary>Asked for each time, because the options dialog replaces them wholesale.</summary>
    private AppSettings _settings => _getSettings();

    private readonly TabStrip _tabs = new() { Dock = DockStyle.Top };

    private readonly Panel _pageHost = new() { Dock = DockStyle.Fill };
    private readonly List<Panel> _pages = [];
    private readonly ScriptViewerPanel _scriptViewer = new();

    private readonly Tips _toolTip = new();

    // --- Sort videos by script ---

    private readonly TextBox _txtVideoFolder = NewTextBox();
    private readonly CheckBox _chkVideoSubfolders = NewCheckBox("Include subfolders, so videos sorted before are checked again");

    private readonly ListBox _lstScriptFolders = new() {
        Dock = DockStyle.Fill,
        Height = 110,
        IntegralHeight = false,
        HorizontalScrollbar = true,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        Margin = new Padding(0, 4, 6, 4)
    };

    private readonly Button _btnAddScriptFolder = NewSmallButton("Add...");
    private readonly Button _btnRemoveScriptFolder = NewSmallButton("Remove");
    private readonly CheckBox _chkScriptSubfolders = NewCheckBox("Search subfolders of the funscript folders");

    private readonly TextBox _txtMultiAxisFolder = NewTextBox();
    private readonly TextBox _txtSingleAxisFolder = NewTextBox();
    private readonly TextBox _txtNoScriptFolder = NewTextBox();
    private readonly CheckBox _chkMoveScripts = NewCheckBox("Move the funscripts beside a video along with it");

    private readonly Button _btnPreview = NewSmallButton("Preview");
    private readonly Button _btnSort = NewButton("Sort Videos", Theme.PrimaryAction);

    private readonly Label _lblStatus = new() {
        AutoSize = true,
        ForeColor = Theme.MutedText,
        Margin = new Padding(0, 4, 0, 4)
    };

    private readonly TextBox _txtSummary = new() {
        Multiline = true,
        ReadOnly = true,
        WordWrap = false,
        ScrollBars = ScrollBars.Both,
        Height = 300,
        Dock = DockStyle.Fill,
        Font = Theme.LogFont,
        BackColor = Theme.Well,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 4)
    };

    private bool _busy;

    private readonly ScriptNameFixPanel _nameFix;

    /// <param name="settings">The live settings.</param>
    /// <param name="saveSettings">Writes the settings to disk.</param>
    /// <param name="libraryEdited">Saves changes a tool made to the favorites, playlists and tags, and has the library take them up.</param>
    public ToolsView(Func<AppSettings> settings, Action saveSettings, Action libraryEdited) {
        _getSettings = settings;
        _saveSettings = saveSettings;
        _nameFix = new ScriptNameFixPanel(settings, ShowScript, libraryEdited);
        Merge = new MergeView(settings, saveSettings, ShowScript, () => FilesBusy);

        BuildUi();
        LoadVideoSort(_settings.VideoSort);

        // A tool can move the very files a merge is reading.
        Merge.BusyChanged += () => {
            _nameFix.Enabled = !Merge.Busy;
            _pages[(int)ToolPage.SortVideos].Enabled = !Merge.Busy;
        };
    }

    public MergeView Merge { get; }

    /// <summary>Whether a tool other than the merge is reading or changing files just now.</summary>
    public bool FilesBusy => _busy || _nameFix.Busy;

    private bool _movedFiles;

    /// <summary>Whether any tool moved or renamed files since this was last asked.</summary>
    public bool TakeMovedFiles() {
        bool moved = _movedFiles || _nameFix.ChangedFiles;
        _movedFiles = false;
        _nameFix.ChangedFiles = false;

        return moved;
    }

    public void Show(ToolPage page) => _tabs.SelectedIndex = (int)page;

    /// <summary>Shows a scene's axes in the script viewer.</summary>
    public void ShowScript(SceneScripts scene) {
        Show(ToolPage.ScriptViewer);
        _ = _scriptViewer.ShowAsync(scene);
    }

    /// <summary>Copies what the pages hold into the settings.</summary>
    public void CommitSettings() {
        SaveVideoSort();
        _nameFix.SaveSettings();
        Merge.CommitSettings();
    }

    // --- Layout ---

    private void BuildUi() {
        Dock = DockStyle.Fill;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        _tabs.SelectedIndexChanged += (_, _) => {
            for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = i == _tabs.SelectedIndex;
        };

        // In the order of ToolPage.
        AddPage("Merge Videos", PageOf(Merge));
        AddPage("Bulk Operations", PageOf(_nameFix, PagePadding));
        AddPage("Sort Videos by Script", BuildVideoSortPage());
        AddPage("Script Viewer", PageOf(_scriptViewer, PagePadding));

        ConfigureToolTips();

        // Fill first, then the edge.
        Controls.Add(_pageHost);
        Controls.Add(_tabs);

        _tabs.SelectedIndex = 0;
    }

    private void AddPage(string name, Panel page) {
        page.Visible = false;
        _pages.Add(page);
        _pageHost.Controls.Add(page);
        _tabs.Add(name);
    }

    private Panel BuildVideoSortPage() {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = PagePadding };
        TableLayoutPanel grid = NewGrid();

        _btnAddScriptFolder.Click += (_, _) => AddScriptFolder();
        _btnRemoveScriptFolder.Click += (_, _) => RemoveScriptFolder();
        _lstScriptFolders.KeyDown += (_, e) => {
            if (e.KeyCode == Keys.Delete) RemoveScriptFolder();
        };

        _btnPreview.Click += async (_, _) => await SortVideosAsync(apply: false);
        _btnSort.Click += async (_, _) => await SortVideosAsync(apply: true);
        _btnSort.Margin = new Padding(0, 4, 4, 4);

        AddFullWidthRow(grid, NewHint(
            "Moves each video into a folder by whether a multi-axis funscript exists for it. A "
            + "script belongs to a video by name: Scene.funscript is its main script, and "
            + "Scene.twist.funscript (or an axis embedded in the main script) makes it multi-axis.",
            margin: 12));

        AddRow(grid, "Video folder:", _txtVideoFolder, BrowseButton(_txtVideoFolder));
        AddFullWidthRow(grid, _chkVideoSubfolders, indent: true);

        var folderButtons = new FlowLayoutPanel {
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(0)
        };
        folderButtons.Controls.AddRange([_btnAddScriptFolder, _btnRemoveScriptFolder]);

        AddRow(grid, "Funscript folders:", _lstScriptFolders, folderButtons);
        AddHint(grid, "Funscripts beside the videos are always found; add any other folders that hold scripts.");
        AddFullWidthRow(grid, _chkScriptSubfolders, indent: true);

        AddRow(grid, "Multi-axis folder:", _txtMultiAxisFolder);
        AddRow(grid, "Single-axis folder:", _txtSingleAxisFolder);
        AddRow(grid, "No-script folder:", _txtNoScriptFolder);
        AddHint(grid,
            "Created inside the video folder unless a full path is given. Leave one blank to "
            + "leave those videos where they are, or give two the same name to put both groups together.");

        AddFullWidthRow(grid, _chkMoveScripts, indent: true);
        AddHint(grid, "Scripts kept in the funscript folders are only read, never moved.");

        var actions = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0), WrapContents = false };
        actions.Controls.AddRange([_btnSort, _btnPreview]);

        AddRow(grid, string.Empty, actions);
        AddFullWidthRow(grid, _lblStatus);
        AddRow(grid, "Result:", _txtSummary);

        page.Controls.Add(grid);

        return page;
    }

    private static readonly Padding PagePadding = new(15, 10, 10, 10);

    private static Panel PageOf(Control content, Padding padding = default) {
        var page = new Panel { Dock = DockStyle.Fill, Padding = padding };
        page.Controls.Add(content);

        return page;
    }

    private static TableLayoutPanel NewGrid() {
        var grid = new TableLayoutPanel {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            Padding = new Padding(0, 0, 20, 0)
        };

        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, CaptionWidth));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        return grid;
    }

    private static void AddRow(TableLayoutPanel grid, string caption, Control input, Control? trailing = null) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        grid.Controls.Add(new Label {
            Text = caption,
            AutoSize = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Top,
            Margin = new Padding(0, 8, 6, 0)
        }, 0, row);

        grid.Controls.Add(input, 1, row);
        if (trailing is not null) grid.Controls.Add(trailing, 2, row);
    }

    private static void AddFullWidthRow(TableLayoutPanel grid, Control control, bool indent = false) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        int column = indent ? 1 : 0;
        grid.Controls.Add(control, column, row);
        grid.SetColumnSpan(control, 3 - column);
    }

    private static void AddHint(TableLayoutPanel grid, string text) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        Label hint = NewHint(text, margin: 12);
        grid.Controls.Add(hint, 1, row);
        grid.SetColumnSpan(hint, 2);
    }

    private static Label NewHint(string text, int margin) => new() {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(560, 0),
        ForeColor = Theme.MutedText,
        Margin = new Padding(0, 0, 0, margin)
    };

    private Button BrowseButton(TextBox target) {
        Button button = NewSmallButton("Browse...");
        button.Click += (_, _) => {
            if (PickFolder(target.Text) is { } folder) target.Text = folder;
        };

        return button;
    }

    private static TextBox NewTextBox() => new() {
        Dock = DockStyle.Fill,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 4)
    };

    private static CheckBox NewCheckBox(string caption) => new() {
        Text = caption,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 4, 6, 8)
    };

    private static Button NewButton(string caption, Color background) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        BackColor = background,
        Margin = new Padding(6, 0, 0, 0),
        Padding = new Padding(6, 0, 6, 0)
    };

    private static Button NewSmallButton(string caption) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        Margin = new Padding(0, 4, 4, 4)
    };

    private void ConfigureToolTips() {
        _toolTip.SetToolTip(_tabs, point => _tabs.TabAt(point) switch {
            (int)ToolPage.Merge => "Joins several videos and their funscripts into one of each.",
            (int)ToolPage.BulkOperations => "Fixes script names, merges axis files, finds alternate scripts and removes duplicate videos, many at a time.",
            (int)ToolPage.SortVideos => "Moves videos into folders by whether they have a multi-axis script, a single-axis script or none.",
            (int)ToolPage.ScriptViewer => "Shows every axis of a funscript, with its speeds.",
            _ => null
        });
        _toolTip.SetToolTip(_btnAddScriptFolder, "Adds a folder to search for funscripts.");
        _toolTip.SetToolTip(_btnRemoveScriptFolder, "Takes the selected folder off the list. The folder itself is not touched.");
        _toolTip.SetToolTip(_txtSummary, "Where each video would go, or went.");
        _toolTip.SetToolTip(_txtVideoFolder, "The folder of videos to sort. The sorted folders are made inside it.");
        _toolTip.SetToolTip(_chkVideoSubfolders, "Walks every folder under the video folder, the sorted ones included, so a video whose multi-axis script has turned up since the last sort moves across.");
        _toolTip.SetToolTip(_lstScriptFolders, "Folders searched for funscripts, as well as the videos' own folders. Select one and press Delete to remove it.");
        _toolTip.SetToolTip(_chkScriptSubfolders, "Searches every folder under each funscript folder, not just its top level.");
        _toolTip.SetToolTip(_txtMultiAxisFolder, "Where videos with a multi-axis script go.");
        _toolTip.SetToolTip(_txtSingleAxisFolder, "Where videos with only a single-axis script go.");
        _toolTip.SetToolTip(_txtNoScriptFolder, "Where videos with no script at all go.");
        _toolTip.SetToolTip(_chkMoveScripts, "Keeps each video paired with the scripts in its own folder. A video is left in place rather than split from its scripts when either name is already taken.");
        _toolTip.SetToolTip(_btnPreview, "Shows where every video would go, without moving anything.");
        _toolTip.SetToolTip(_btnSort, $"Moves the videos and writes {VideoScriptSorter.ManifestFileName} in the video folder, listing every move so it can be undone.");
        _toolTip.CoverCaptions(this);
    }

    // --- Settings to controls and back ---

    private void LoadVideoSort(VideoSortSettings sort) {
        _txtVideoFolder.Text = sort.VideoFolder.Length > 0 ? sort.VideoFolder : DefaultVideoFolder();
        _chkVideoSubfolders.Checked = sort.IncludeVideoSubfolders;

        _lstScriptFolders.Items.Clear();
        foreach (string folder in sort.ScriptFolders) _lstScriptFolders.Items.Add(folder);

        _chkScriptSubfolders.Checked = sort.SearchScriptSubfolders;
        _txtMultiAxisFolder.Text = sort.MultiAxisFolder;
        _txtSingleAxisFolder.Text = sort.SingleAxisFolder;
        _txtNoScriptFolder.Text = sort.NoScriptFolder;
        _chkMoveScripts.Checked = sort.MoveScriptsWithVideos;
    }

    private void SaveVideoSort() {
        VideoSortSettings sort = _settings.VideoSort;

        sort.VideoFolder = _txtVideoFolder.Text;
        sort.IncludeVideoSubfolders = _chkVideoSubfolders.Checked;
        sort.ScriptFolders = [.. _lstScriptFolders.Items.Cast<string>()];
        sort.SearchScriptSubfolders = _chkScriptSubfolders.Checked;
        sort.MultiAxisFolder = _txtMultiAxisFolder.Text;
        sort.SingleAxisFolder = _txtSingleAxisFolder.Text;
        sort.NoScriptFolder = _txtNoScriptFolder.Text;
        sort.MoveScriptsWithVideos = _chkMoveScripts.Checked;

        sort.Normalize();
    }

    /// <summary>The input folder, which is where videos waiting to be merged usually are.</summary>
    private string DefaultVideoFolder() {
        try {
            return MergeOptions.ResolvePath(_settings.InputFolder);
        } catch (ArgumentException) {
            return string.Empty;
        }
    }

    private void AddScriptFolder() {
        string? start = _lstScriptFolders.SelectedItem as string ?? _txtVideoFolder.Text;
        if (PickFolder(start) is not { } folder) return;

        bool known = _lstScriptFolders.Items.Cast<string>()
            .Any(existing => string.Equals(existing, folder, StringComparison.OrdinalIgnoreCase));

        if (!known) _lstScriptFolders.Items.Add(folder);
    }

    private void RemoveScriptFolder() {
        int index = _lstScriptFolders.SelectedIndex;
        if (index < 0) return;

        _lstScriptFolders.Items.RemoveAt(index);
        if (_lstScriptFolders.Items.Count > 0) _lstScriptFolders.SelectedIndex = Math.Min(index, _lstScriptFolders.Items.Count - 1);
    }

    private string? PickFolder(string? start) {
        using var dialog = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = "Choose a folder" };

        try {
            if (!string.IsNullOrWhiteSpace(start) && Directory.Exists(start)) dialog.InitialDirectory = Path.GetFullPath(start);
        } catch (ArgumentException) {
            // An unusable path is exactly when the browser is most useful, so open it anyway.
        }

        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    // --- Sorting ---

    /// <summary>
    /// Plans the sort, and with <paramref name="apply"/> moves the videos after a confirmation.
    /// The work runs off the UI thread: planning reads every matching script.
    /// </summary>
    private async Task SortVideosAsync(bool apply) {
        SaveVideoSort();
        _saveSettings();
        VideoSortSettings sort = _settings.VideoSort.Clone();

        string root;

        try {
            root = Path.GetFullPath(sort.VideoFolder);
        } catch (ArgumentException) {
            SetStatus("The video folder is not a valid path.", LogLevel.Error);
            return;
        }

        if (sort.VideoFolder.Length == 0 || !Directory.Exists(root)) {
            SetStatus($"Video folder not found: {sort.VideoFolder}", LogLevel.Error);
            return;
        }

        var progress = new Progress<string>(message => SetStatus(message, Theme.MutedText));
        SetBusy(true);

        try {
            VideoSortPlan plan = await Task.Run(() => VideoScriptSorter.PlanAsync(sort, _settings.VideoExtensions, progress));
            _txtSummary.Text = DescribePlan(plan);

            if (plan.Entries.Count == 0) {
                SetStatus("No videos found in that folder.", LogLevel.Warning);
                return;
            }

            string counts = $"{plan.CountOf(ScriptAvailability.MultiAxis):N0} multi-axis, "
                            + $"{plan.CountOf(ScriptAvailability.SingleAxis):N0} single-axis, "
                            + $"{plan.CountOf(ScriptAvailability.NoScript):N0} without a script";

            if (!apply || plan.MoveCount == 0) {
                SetStatus(
                    plan.MoveCount == 0
                        ? $"{counts}. Nothing needs moving."
                        : $"Preview: {counts}. {plan.MoveCount:N0} videos would move. Nothing was moved.",
                    LogLevel.Info);
                return;
            }

            DialogResult confirmation = MessageBox.Show(
                this,
                $"Move {plan.MoveCount:N0} videos into their folders?\n\n{counts}.\n\n"
                + $"Every move is recorded in {VideoScriptSorter.ManifestFileName} in the video folder.",
                "Sort Videos",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question);

            if (confirmation != DialogResult.OK) {
                SetStatus("Sort cancelled. Nothing was moved.", Theme.MutedText);
                return;
            }

            VideoSortResult result = await Task.Run(() => VideoScriptSorter.Apply(plan, progress));
            _movedFiles |= result.VideosMoved > 0;

            if (result.Failures.Count > 0) {
                _txtSummary.Text = "Could not move:\r\n"
                                   + string.Join("\r\n", result.Failures.Select(failure => "  " + failure))
                                   + "\r\n\r\n" + _txtSummary.Text;
            }

            SetStatus(
                $"Done: {result.VideosMoved:N0} videos and {result.ScriptsMoved:N0} funscripts moved"
                + (result.Failures.Count > 0 ? $", {result.Failures.Count:N0} could not be moved." : "."),
                result.Failures.Count > 0 ? LogLevel.Warning : LogLevel.Success);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            SetStatus($"Sorting failed: {ex.Message}", LogLevel.Error);
        } finally {
            SetBusy(false);
        }
    }

    private static string DescribePlan(VideoSortPlan plan) {
        var text = new StringBuilder();

        foreach (string folder in plan.MissingScriptFolders) text.AppendLine($"Funscript folder not found, skipped: {folder}");
        if (plan.MissingScriptFolders.Count > 0) text.AppendLine();

        (ScriptAvailability Group, string Title)[] groups = [
            (ScriptAvailability.MultiAxis, "Multi-axis"),
            (ScriptAvailability.SingleAxis, "Single-axis"),
            (ScriptAvailability.NoScript, "No script")
        ];

        foreach ((ScriptAvailability group, string title) in groups) {
            List<VideoSortEntry> entries = [.. plan.Entries.Where(entry => entry.Availability == group)];
            if (entries.Count == 0) continue;

            text.AppendLine($"{title} ({entries.Count:N0}):");

            foreach (VideoSortEntry entry in entries) {
                string name = Path.GetRelativePath(plan.VideoRoot, entry.VideoPath);
                string axes = entry.Axes.Count > 0 ? $"  [{string.Join(", ", entry.Axes)}]" : string.Empty;
                string where = entry.Target is not null
                    ? $"  -> {Path.GetRelativePath(plan.VideoRoot, Path.GetDirectoryName(entry.Target)!)}"
                    : $"  (stays: {entry.Note})";
                string scripts = entry.Companions.Count > 0 ? $"  +{entry.Companions.Count} script{(entry.Companions.Count == 1 ? "" : "s")}" : string.Empty;

                text.AppendLine($"  {name}{axes}{where}{scripts}");
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    private void SetBusy(bool busy) {
        _busy = busy;
        _btnPreview.Enabled = !busy;
        _btnSort.Enabled = !busy;
        UseWaitCursor = busy;
    }

    private void SetStatus(string message, LogLevel level) => SetStatus(message, Theme.ForLogLevel(level));

    private void SetStatus(string message, Color colour) {
        _lblStatus.Text = message;
        _lblStatus.ForeColor = colour;
    }
}
