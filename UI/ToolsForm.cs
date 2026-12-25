using System.Text;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// One-off jobs that work on files rather than on the merge: each tool is a page, picked from
/// the rail on the left like the pages of <see cref="OptionsForm"/>.
/// </summary>
/// <remarks>
/// A tool's fields are remembered in <see cref="AppSettings"/> as they are used, so the caller
/// should save the settings once the window closes.
/// </remarks>
public sealed class ToolsForm : Form
{
    private const int CaptionWidth = 170;

    private readonly AppSettings _settings;

    private readonly ListBox _tools = new() {
        Dock = DockStyle.Fill,
        BorderStyle = BorderStyle.None,
        IntegralHeight = false,
        ForeColor = Color.White
    };

    private readonly Panel _pageHost = new() { Dock = DockStyle.Fill, Padding = new Padding(15, 5, 5, 5) };
    private readonly List<Panel> _pages = [];

    private readonly Button _btnClose = NewButton("Close", Theme.SecondaryAction);

    private readonly ToolTip _toolTip = new() {
        AutoPopDelay = 15000,
        InitialDelay = 400,
        ReshowDelay = 400,
        ShowAlways = true
    };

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

    public ToolsForm(AppSettings settings) {
        _settings = settings;
        _nameFix = new ScriptNameFixPanel(settings);

        BuildUi();
        LoadVideoSort(settings.VideoSort);
    }

    /// <summary>Whether any tool moved files, which the caller may want to rescan for.</summary>
    public bool MovedFiles { get; private set; }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        // Closing mid-move would leave the work running behind a window that is gone.
        if (_busy || _nameFix.Busy) {
            e.Cancel = true;
            return;
        }

        SaveVideoSort();
        _nameFix.SaveSettings();
        MovedFiles |= _nameFix.ChangedFiles;
        base.OnFormClosing(e);
    }

    // --- Layout ---

    private void BuildUi() {
        Text = "Tools";
        Size = new Size(1200, 780);
        MinimumSize = new Size(820, 520);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        _tools.BackColor = Theme.Well;
        _tools.SelectedIndexChanged += (_, _) => {
            for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = i == _tools.SelectedIndex;
        };

        _btnClose.DialogResult = DialogResult.Cancel;
        CancelButton = _btnClose;

        AddPage("Sort Videos by Script", BuildVideoSortPage());
        AddPage("Fix Script Names", BuildNameFixPage());
        AddPage("Script Viewer", BuildScriptViewerPage());

        ConfigureToolTips();

        var rail = new Panel { Dock = DockStyle.Left, Width = 190, BackColor = Theme.SidePanel, Padding = new Padding(10) };
        rail.Controls.Add(_tools);

        var bar = new FlowLayoutPanel {
            Dock = DockStyle.Bottom,
            Height = 55,
            Padding = new Padding(10),
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = Theme.Toolbar
        };
        bar.Controls.Add(_btnClose);

        // Fill first, then the edges from innermost outward.
        Controls.Add(_pageHost);
        Controls.Add(bar);
        Controls.Add(rail);

        _tools.SelectedIndex = 0;
        ActiveControl = _tools;
    }

    private void AddPage(string name, Panel page) {
        page.Visible = false;
        _pages.Add(page);
        _pageHost.Controls.Add(page);
        _tools.Items.Add(name);
    }

    private Panel BuildVideoSortPage() {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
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

    private Panel BuildNameFixPage() {
        var page = new Panel { Dock = DockStyle.Fill };
        page.Controls.Add(_nameFix);

        return page;
    }

    private static Panel BuildScriptViewerPage() {
        var page = new Panel { Dock = DockStyle.Fill };
        page.Controls.Add(new ScriptViewerPanel());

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

    private static Button NewButton(string caption, Color background) => new() {
        Text = caption,
        AutoSize = true,
        ForeColor = Color.White,
        BackColor = background,
        FlatStyle = FlatStyle.Flat,
        Margin = new Padding(6, 0, 0, 0),
        Padding = new Padding(10, 4, 10, 4)
    };

    private static Button NewSmallButton(string caption) => new() {
        Text = caption,
        AutoSize = true,
        ForeColor = Color.White,
        BackColor = Theme.SecondaryAction,
        FlatStyle = FlatStyle.Flat,
        Margin = new Padding(0, 4, 4, 4)
    };

    private void ConfigureToolTips() {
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
            MovedFiles |= result.VideosMoved > 0;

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
        _btnClose.Enabled = !busy;
        UseWaitCursor = busy;
    }

    private void SetStatus(string message, LogLevel level) => SetStatus(message, Theme.ForLogLevel(level));

    private void SetStatus(string message, Color colour) {
        _lblStatus.Text = message;
        _lblStatus.ForeColor = colour;
    }
}
