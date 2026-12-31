using System.ComponentModel;
using System.Diagnostics;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// The Bulk Operations tool: finds scripts whose names are close to a video with no script,
/// such as one with "1080p" or "AV1" on the end, and renames them to match once checked. It
/// also finds separate axis files and merges them into their main script, other scripts for a video,
/// and extra copies of videos.
/// </summary>
public sealed class ScriptNameFixPanel : UserControl
{
    private const int VideoColumn = 0;
    private const int ScriptColumn = 1;
    private const int MatchColumn = 2;
    private const int ActionColumn = 3;

    /// <summary>
    /// The least score checked without asking, when nothing else competes for the video: names
    /// that differ only by punctuation or tags. Looser matches are listed for you to decide.
    /// </summary>
    private const int AutoCheckScore = 95;

    private readonly Func<AppSettings> _getSettings;
    private readonly Action<SceneScripts> _viewScript;
    private readonly Action _libraryEdited;

    /// <summary>Asked for each time, because the options dialog replaces them wholesale.</summary>
    private AppSettings _settings => _getSettings();

    private readonly FolderListEditor _videoFolders = new() { Dock = DockStyle.Fill, Height = FolderListEditor.CompactHeight };
    private readonly FolderListEditor _scriptFolders = new() { Dock = DockStyle.Fill, Height = FolderListEditor.CompactHeight };
    private readonly FolderListEditor _skipFolders = new() { Dock = DockStyle.Fill, Height = FolderListEditor.CompactHeight };
    private readonly CheckBox _chkSubfolders = new() { Text = "Include subfolders", AutoSize = true, Checked = true, Margin = new Padding(0, 4, 6, 6) };

    private readonly Button _btnFind = NewButton("Find Matches", Theme.PrimaryAction);
    private readonly Button _btnFindAxes = NewButton("Find Axis Files", Theme.PrimaryAction);
    private readonly Button _btnFindAlternates = NewButton("Find Alternates", Theme.PrimaryAction);
    private readonly Button _btnFindDuplicates = NewButton("Find Duplicate Videos", Theme.PrimaryAction);

    /// <summary>Shown while duplicates are removed: each is read in full first, which takes minutes for many.</summary>
    private readonly Button _btnCancel = NewButton("Cancel", Theme.SecondaryAction);
    private CancellationTokenSource? _removing;
    private readonly Button _btnHistory = NewButton("History...", Theme.SecondaryAction);
    private readonly Button _btnWarnings = NewButton("Warnings", Theme.SecondaryAction);
    private readonly Button _btnApply = NewButton("Rename Checked", Theme.PrimaryAction);
    private readonly Button _btnCompare = NewButton("Compare...", Theme.SecondaryAction);
    private readonly Label _lblStatus = new() { AutoSize = true, ForeColor = Theme.MutedText, Margin = new Padding(10, 9, 0, 0) };

    private readonly ListView _list = new DoubleBufferedListView {
        Dock = DockStyle.Fill,
        View = View.Details,
        CheckBoxes = true,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        OwnerDraw = true,
        ShowItemToolTips = true,
        BorderStyle = BorderStyle.FixedSingle
    };

    private readonly Tips _toolTip = new();

    private enum ListMode { Rename, Merge, Alternates, Duplicates }

    /// <summary>What the list shows, and so what the button does with the checked rows.</summary>
    private ListMode _mode;

    private bool _merging => _mode == ListMode.Merge;

    private IReadOnlyList<string> _warnings = [];
    private bool _busy;

    /// <summary>Set while rows are checked in code, so that is not taken as the user choosing.</summary>
    private bool _checking;

    /// <summary>Set while a row is double-clicked, which opens it rather than checking it.</summary>
    private bool _opening;

    public ScriptNameFixPanel(Func<AppSettings> settings, Action<SceneScripts> viewScript, Action libraryEdited) {
        _getSettings = settings;
        _libraryEdited = libraryEdited;
        _viewScript = viewScript;
        Dock = DockStyle.Fill;

        BuildUi();
        LoadSettings();
    }

    /// <summary>Whether any script was renamed or copied, which the caller may want to rescan for.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ChangedFiles { get; set; }

    /// <summary>Whether a search or a rename is running, when the window should not close.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Busy => _busy;

    private void BuildUi() {
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 0, 20, 0) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LogicalToDeviceUnits(170)));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        int top = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var intro = new Label {
            Text = "Works on many scripts at once. Nothing is changed until you check rows and click the last button." + Environment.NewLine
                   + "Find Matches: scripts named almost like a video that has none, to rename to match, or to copy if another video uses them." + Environment.NewLine
                   + "Find Axis Files: separate axis files, such as \"Scene.roll.funscript\", to merge into their main script." + Environment.NewLine
                   + "Find Alternates: other scripts for a video that already has one, to pick from in the player." + Environment.NewLine
                   + "Find Duplicate Videos: extra copies of the same video, to remove. Their other scripts become alternates of the one kept.",
            AutoSize = true,
            MaximumSize = new Size(LogicalToDeviceUnits(930), 0),
            ForeColor = Theme.MutedText,
            Margin = new Padding(0, 0, 0, 12)
        };
        grid.Controls.Add(intro, 0, top);
        grid.SetColumnSpan(intro, 2);

        // The three folder lists side by side, so the suggestions keep most of the page.
        var folders = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 0, 0, 4) };

        foreach ((string caption, FolderListEditor editor, string tip) in new[] {
                     ("Video folders", _videoFolders, "Searched for videos with no script."),
                     ("Funscript folders", _scriptFolders, "Searched for scripts, as well as the video folders."),
                     ("Skip folders", _skipFolders, "Left out, videos and scripts alike: a folder of videos waiting to be scripted, say.")
                 }) {
            folders.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3F));
            var column = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, Margin = new Padding(0, 0, 12, 0) };
            column.Controls.Add(new Label { Text = caption, AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
            column.Controls.Add(editor);
            _toolTip.SetToolTip(editor, tip);
            folders.Controls.Add(column);
        }

        int foldersRow = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(folders, 0, foldersRow);
        grid.SetColumnSpan(folders, 2);

        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 2) };
        actions.Controls.AddRange([_btnFind, _btnFindAxes, _btnFindAlternates, _btnFindDuplicates, _btnCompare, _btnApply, _btnCancel]);

        int subfoldersRow = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _chkSubfolders.Margin = new Padding(0, 2, 18, 2);
        _chkSubfolders.Anchor = AnchorStyles.Left;
        var options = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        options.Controls.AddRange([_chkSubfolders, _btnHistory]);
        grid.Controls.Add(options, 0, subfoldersRow);
        grid.SetColumnSpan(options, 2);

        int actionsRow = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(actions, 0, actionsRow);
        grid.SetColumnSpan(actions, 2);

        int statusRow = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _lblStatus.Margin = new Padding(0, 2, 0, 6);
        _lblStatus.MaximumSize = new Size(LogicalToDeviceUnits(760), 0);
        _lblStatus.Anchor = AnchorStyles.Left;
        _btnWarnings.Visible = false;
        _btnWarnings.ForeColor = Theme.ForLogLevel(LogLevel.Warning);
        var status = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        status.Controls.AddRange([_btnWarnings, _lblStatus]);
        grid.Controls.Add(status, 0, statusRow);
        grid.SetColumnSpan(status, 2);

        _btnFind.Click += async (_, _) => await FindAsync();
        _btnFindAxes.Click += async (_, _) => await FindAxesAsync();
        _btnFindAlternates.Click += async (_, _) => await FindAlternatesAsync();
        _btnFindDuplicates.Click += async (_, _) => await FindDuplicatesAsync();
        _btnCancel.Visible = false;
        _btnCancel.Click += (_, _) => {
            _btnCancel.Enabled = false;
            _removing?.Cancel();
        };
        _btnHistory.Click += async (_, _) => await ShowHistoryAsync();
        _btnWarnings.Click += (_, _) => ShowWarnings();
        _btnApply.Click += async (_, _) => await (_mode switch {
            ListMode.Merge => MergeAsync(),
            ListMode.Alternates => AddAlternatesAsync(),
            ListMode.Duplicates => RemoveDuplicatesAsync(),
            _ => ApplyAsync()
        });
        _btnCompare.Click += (_, _) => CompareOrSwap();
        _btnApply.Enabled = false;
        _btnCompare.Enabled = false;

        _list.BackColor = Theme.Well;
        _list.ForeColor = Theme.Text;
        _list.Columns.Add("Video", 380);
        _list.Columns.Add("Script", 380);
        _list.Columns.Add("Match", 200);
        _list.Columns.Add("Action", 260);
        _list.Resize += (_, _) => SizeColumns();
        _list.DrawColumnHeader += DrawHeader;
        _list.DrawItem += (_, e) => Theme.DrawRow(e, inset: 4);
        _list.SelectedIndexChanged += (_, _) => UpdateCompare();
        _list.MouseDown += (_, e) => _opening = e.Clicks == 2 && e.Button == MouseButtons.Left
                                                && _list.HitTest(e.Location) is { Item: not null, Location: not ListViewHitTestLocations.StateImage };
        _list.MouseDoubleClick += (_, _) => {
            if (!_opening) return;
            _opening = false;
            Compare();
        };
        _list.KeyDown += (_, e) => {
            if (e.KeyCode != Keys.Enter) return;
            e.Handled = true;
            Compare();
        };
        _list.ItemCheck += (_, e) => {
            if (!_checking && _list.Items[e.Index].Tag is AxisMergeCandidate { Problem: not null } or DuplicateCandidate { Problem: not null }) e.NewValue = CheckState.Unchecked;

            // The list checks a row that is double-clicked anywhere on it.
            if (_opening && !_checking) e.NewValue = e.CurrentValue;

            // A rename that cannot be made is shown, but cannot be chosen.
            if (!_checking && _list.Items[e.Index].Tag is NameFixCandidate { Conflict: not null }) e.NewValue = CheckState.Unchecked;
        };
        _list.ItemChecked += (_, e) => OnChecked(e.Item);
        _list.ContextMenuStrip = BuildMenu();

        _toolTip.SetToolTip(_btnFind, "Lists the suggestions. Nothing is changed until you click Rename Checked.");
        _toolTip.SetToolTip(_btnCompare, "Plays the selected video over the suggested script, with the length of each, to check that they match. Double-clicking a row does the same.");
        _toolTip.SetToolTip(_btnFindAxes, "Lists the scripts with separate axis files. Nothing is changed until you click Merge Checked.");
        _toolTip.SetToolTip(_btnFindAlternates, "Lists scripts that look like another version, such as by another author, of one a video has. No file is changed.");
        _toolTip.SetToolTip(_btnFindDuplicates, "Lists videos that are the same file, byte for byte. Nothing is removed until you click Remove Checked.");
        _toolTip.SetToolTip(_btnCancel, "Stops after what is being checked now. Those already removed stay removed.");
        _toolTip.SetToolTip(_chkSubfolders, "Searches every folder under those listed, not just their top level.");
        _toolTip.SetToolTip(_btnHistory, "What has been done here, run by run, with a way to undo it.");
        _toolTip.SetToolTip(_btnWarnings, "Axis files that are missing their main script, or could not be placed.");
        _toolTip.SetToolTip(_btnApply, "Changes the checked scripts. Each change is kept in History, where it can be undone.");
        _toolTip.SetToolTip(_skipFolders, "Videos and scripts in these folders, and under them, are left out.");

        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 4, 20, 0) };
        listHost.Controls.Add(_list);

        Controls.Add(listHost);
        Controls.Add(grid);
    }

    /// <summary>The columns shared out across the list's width, so none runs off the edge.</summary>
    private void SizeColumns() {
        int width = _list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - LogicalToDeviceUnits(4);
        if (width <= 0) return;

        float[] shares = [0.355F, 0.355F, 0.16F, 0.13F];
        for (int i = 0; i < shares.Length; i++) _list.Columns[i].Width = (int)(width * shares[i]);
    }

    private ContextMenuStrip BuildMenu() {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        Theme.StyleMenu(menu);

        var compare = new ToolStripMenuItem("Compare...");
        compare.Click += (_, _) => CompareOrSwap();

        var video = new ToolStripMenuItem("Show Video in Folder");
        var script = new ToolStripMenuItem("Show Script in Folder");

        video.Click += (_, _) => {
            if (SelectedFiles is { Video: { } path }) ShowInFolder(path);
        };

        script.Click += (_, _) => {
            if (SelectedFiles is { } files) ShowInFolder(files.Script);
        };

        var uncheck = new ToolStripMenuItem("Uncheck All");
        uncheck.Click += (_, _) => {
            foreach (ListViewItem row in _list.Items) row.Checked = false;
        };

        // Only for duplicates, where every row is as sure as the next.
        var check = new ToolStripMenuItem("Check All");
        check.Click += (_, _) => {
            foreach (ListViewItem row in _list.Items) row.Checked = true;
        };

        menu.Items.AddRange([compare, new ToolStripSeparator(), video, script, new ToolStripSeparator(), check, uncheck]);
        menu.Opening += (_, e) => {
            e.Cancel = SelectedFiles is null;
            compare.Text = _btnCompare.Text;
            video.Enabled = SelectedFiles?.Video is not null;
            check.Visible = _mode == ListMode.Duplicates;
            script.Text = _mode == ListMode.Duplicates ? "Show Kept Video in Folder" : "Show Script in Folder";
        };

        return menu;
    }

    /// <summary>The selected row's script, and its video if it has one. For a duplicate, the video kept and the one removed.</summary>
    private (string Script, string? Video)? SelectedFiles => _list.SelectedItems.Count == 0 ? null : _list.SelectedItems[0].Tag switch {
        NameFixCandidate rename => (rename.ScriptPath, rename.VideoPaths[0]),
        AxisMergeCandidate merge => (merge.MainPath, merge.VideoPaths.FirstOrDefault()),
        DuplicateCandidate duplicate => (duplicate.Keep.VideoPath, duplicate.Remove.VideoPath),
        _ => null
    };

    private NameFixCandidate? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as NameFixCandidate : null;

    private void DrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e) =>
        Theme.DrawColumnHeader(e, e.Header?.Text ?? string.Empty, _list.Font, inset: 4);

    private static Button NewButton(string caption, Color background) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        BackColor = background,
        Margin = new Padding(0, 4, 6, 4),
        Padding = new Padding(6, 0, 6, 0)
    };

    // --- Settings ---

    private void LoadSettings() {
        ScriptNameFixSettings fix = _settings.NameFix;

        // First use: start from the player's library, which is where these videos live.
        bool fresh = fix.VideoFolders.Count == 0 && fix.ScriptFolders.Count == 0;
        _videoFolders.Folders = fresh ? _settings.Player.VideoFolders : fix.VideoFolders;
        _scriptFolders.Folders = fresh ? _settings.Player.ScriptFolders : fix.ScriptFolders;
        _skipFolders.Folders = fix.SkipFolders;
        _chkSubfolders.Checked = fresh ? _settings.Player.IncludeSubfolders : fix.IncludeSubfolders;
    }

    /// <summary>Copies the fields into the settings; the caller saves them.</summary>
    public void SaveSettings() {
        ScriptNameFixSettings fix = _settings.NameFix;
        fix.VideoFolders = [.. _videoFolders.Folders];
        fix.ScriptFolders = [.. _scriptFolders.Folders];
        fix.SkipFolders = [.. _skipFolders.Folders];
        fix.IncludeSubfolders = _chkSubfolders.Checked;
        fix.Normalize();
    }

    // --- Finding and renaming ---

    private async Task FindAsync() {
        SaveSettings();

        if (_settings.NameFix.VideoFolders.Count == 0) {
            SetStatus("Add a video folder first.", Theme.ForLogLevel(LogLevel.Warning));
            return;
        }

        ScriptNameFixSettings fix = _settings.NameFix.Clone();
        IReadOnlyCollection<string> extensions = _settings.VideoExtensions;

        SetBusy(true, "Looking through the folders...");

        try {
            string[] linked = [.. _settings.Player.Alternates.Select(alternate => alternate.Script)];
            NameFixPlan plan = await Task.Run(() => ScriptNameFixer.Find(fix, extensions, linked: linked));
            SetMode(ListMode.Rename, plan.Warnings);
            Fill(plan);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            SetStatus($"Could not read the folders: {ex.Message}", Theme.ForLogLevel(LogLevel.Error));
        } finally {
            SetBusy(false);
        }
    }

    private void Fill(NameFixPlan plan) {
        _checking = true;
        _list.BeginUpdate();
        _list.Items.Clear();

        foreach (NameFixCandidate candidate in plan.Candidates) {
            var row = new ListViewItem([candidate.VideoName, candidate.ScriptName, candidate.Reason, candidate.Conflict ?? candidate.Action]) {
                Tag = candidate,
                UseItemStyleForSubItems = false,
                ToolTipText = string.Join(Environment.NewLine, [
                    .. candidate.UsedBy is { } user ? [$"\"{user}\" uses this script, and keeps it.", string.Empty] : Array.Empty<string>(),
                    .. candidate.IsCopy ? [$"Copied: \"{candidate.CopyFor}\" keeps using this script too.", string.Empty] : Array.Empty<string>(),
                    .. candidate.LeftBehind.Count > 0
                        ? ["Not renamed with it, so check whether these belong to it:", .. candidate.LeftBehind.Select(path => "    " + path), string.Empty]
                        : Array.Empty<string>(),
                    .. candidate.VideoPaths,
                    string.Empty,
                    .. candidate.IsAlternate
                        ? [.. candidate.Renames.Select(file => file.From), string.Empty, "The video has now:", .. candidate.CurrentScripts]
                        : candidate.Renames.Select(rename => $"{rename.From}{Environment.NewLine}    -> {Path.GetFileName(rename.To)}")
                ])
            };

            row.SubItems[ActionColumn].ForeColor = candidate.Conflict is not null ? Theme.MissingValue : candidate.IsCopy ? Theme.Link : Theme.Text;
            row.SubItems[MatchColumn].ForeColor = candidate.Score >= 95 ? Theme.Success : Theme.MutedText;
            if (candidate.Renames.Count > 1) row.SubItems[ScriptColumn].Text += $"  (+{candidate.Renames.Count - 1} axis file{(candidate.Renames.Count == 2 ? "" : "s")})";

            if (candidate.LeftBehind.Count > 0) {
                row.SubItems[ScriptColumn].Text = $"({candidate.LeftBehind.Count} left behind)  {row.SubItems[ScriptColumn].Text}";
                row.SubItems[ScriptColumn].ForeColor = Theme.ForLogLevel(LogLevel.Warning);
            }

            _list.Items.Add(row);
        }

        // Whether a script is a good alternate is a matter of taste, so those are left to the user.
        if (_mode == ListMode.Rename) CheckObviousOnes();

        _list.EndUpdate();
        _checking = false;

        if (_mode == ListMode.Alternates) {
            string notFound = plan.MissingFolders.Count > 0 ? $" Not found: {string.Join(", ", plan.MissingFolders)}." : string.Empty;
            SetStatus((plan.Candidates.Count == 0
                    ? "No other scripts are close to a video that has one."
                    : $"{plan.Candidates.Count:N0} possible alternate{(plan.Candidates.Count == 1 ? "" : "s")} for {plan.NamesWithSuggestions:N0} video{(plan.NamesWithSuggestions == 1 ? "" : "s")}. Check the ones to add.") + notFound,
                plan.MissingFolders.Count > 0 ? Theme.ForLogLevel(LogLevel.Warning) : Theme.MutedText);
            UpdateApply();
            return;
        }

        int without = plan.UnscriptedNames - plan.NamesWithSuggestions;
        string missing = plan.MissingFolders.Count > 0 ? $" Not found: {string.Join(", ", plan.MissingFolders)}." : string.Empty;

        SetStatus(plan.UnscriptedNames == 0
            ? "Every video has a script." + missing
            : $"{plan.UnscriptedNames:N0} video{(plan.UnscriptedNames == 1 ? "" : "s")} without a script: {plan.NamesWithSuggestions:N0} with a suggestion, "
              + $"{without:N0} with nothing close. Check the ones to fix." + missing,
            plan.MissingFolders.Count > 0 ? Theme.ForLogLevel(LogLevel.Warning) : Theme.MutedText);

        UpdateApply();
    }

    /// <summary>
    /// Checks each video's best suggestion when it is close and nothing else competes: not a
    /// suggestion just as good for the same video, nor another video wanting the same script.
    /// </summary>
    private void CheckObviousOnes() {
        List<ListViewItem> rows = [.. _list.Items.Cast<ListViewItem>()];
        NameFixCandidate Of(ListViewItem row) => (NameFixCandidate)row.Tag!;

        var picks = rows
            .GroupBy(row => Of(row).VideoName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(row => Of(row).Score).ToList())
            .Where(ranked => Of(ranked[0]).Score >= AutoCheckScore
                             && Of(ranked[0]).Conflict is null
                             && (ranked.Count == 1 || Of(ranked[1]).Score < Of(ranked[0]).Score))
            .Select(ranked => ranked[0])
            .ToList();

        // A script one video takes by rename cannot also be taken by another.
        var contested = picks
            .Where(row => !Of(row).IsCopy)
            .GroupBy(row => Of(row).ScriptPath, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group)
            .ToHashSet();

        foreach (ListViewItem row in picks.Where(row => !contested.Contains(row))) row.Checked = true;
    }

    /// <summary>One suggestion per video, and a script renamed for one video only.</summary>
    private void OnChecked(ListViewItem changed) {
        if (_checking || !changed.Checked || changed.Tag is not NameFixCandidate chosen) {
            UpdateApply();
            return;
        }

        _checking = true;

        foreach (ListViewItem row in _list.Items) {
            // A video can have any number of alternates.
            if (row == changed || !row.Checked || row.Tag is not NameFixCandidate other || other.IsAlternate) continue;

            bool sameVideo = string.Equals(other.VideoName, chosen.VideoName, StringComparison.OrdinalIgnoreCase);
            bool sameScript = !chosen.IsCopy && !other.IsCopy && string.Equals(other.ScriptPath, chosen.ScriptPath, StringComparison.OrdinalIgnoreCase);

            if (sameVideo || sameScript) row.Checked = false;
        }

        _checking = false;
        UpdateApply();
    }

    private void UpdateCompare() => _btnCompare.Enabled = SelectedFiles is not null && !_busy;

    /// <summary>Plays the selected video over its suggested script, and on through the rest of the list.</summary>
    private void Compare() {
        if (_busy) return;

        if (_merging) {
            ViewMerge();
            return;
        }

        if (Selected is null) return;

        List<NameFixCandidate> candidates = [.. _list.Items.Cast<ListViewItem>().Select(row => (NameFixCandidate)row.Tag!)];
        NameMatchPreviewForm preview;

        try {
            preview = new NameMatchPreviewForm(
                candidates,
                _list.SelectedIndices[0],
                index => _list.Items[index].Checked,
                (index, check) => _list.Items[index].Checked = check,
                _settings.Player.Volume);
        } catch (Exception ex) when (ex is LibVLCSharp.Shared.VLCException or DllNotFoundException or BadImageFormatException) {
            SetStatus($"The video engine could not start: {ex.Message}", Theme.ForLogLevel(LogLevel.Error));
            return;
        }

        using (preview) {
            preview.ShowDialog(FindForm());
            _settings.Player.Volume = preview.PlayerVolume;

            ListViewItem last = _list.Items[preview.CurrentIndex];
            last.Selected = true;
            last.Focused = true;
            last.EnsureVisible();
        }
    }

    private void UpdateApply() {
        UpdateCompare();

        int count = _list.CheckedItems.Count;
        string action = _mode switch { ListMode.Merge => "Merge Checked", ListMode.Alternates => "Add Checked", ListMode.Duplicates => "Remove Checked", _ => "Rename Checked" };
        _btnApply.Text = count > 0 ? $"{action} ({count})" : action;
        _btnApply.Enabled = count > 0 && !_busy;
    }

    private async Task ApplyAsync() {
        List<NameFixCandidate> chosen = [.. _list.CheckedItems.Cast<ListViewItem>().Select(row => (NameFixCandidate)row.Tag!)];
        if (chosen.Count == 0) return;

        int renames = chosen.Count(candidate => !candidate.IsCopy);
        int copies = chosen.Count - renames;
        int files = chosen.Sum(candidate => candidate.Renames.Count);

        string what = string.Join(" and ", new[] {
            renames > 0 ? $"rename {renames} script{(renames == 1 ? "" : "s")}" : null,
            copies > 0 ? $"copy {copies} script{(copies == 1 ? "" : "s")}" : null
        }.OfType<string>());

        string list = string.Join(Environment.NewLine, chosen.Take(12).Select(candidate => $"  {candidate.ScriptName}  ->  {candidate.VideoName}"))
                      + (chosen.Count > 12 ? $"{Environment.NewLine}  ...and {chosen.Count - 12} more" : string.Empty);

        int leftBehind = chosen.Sum(candidate => candidate.LeftBehind.Count);
        if (leftBehind > 0) {
            list += $"{Environment.NewLine}{Environment.NewLine}Warning: {leftBehind} file{(leftBehind == 1 ? "" : "s")} that may belong to these scripts will keep "
                    + "the old name. Point at the rows marked \"left behind\" to see them. Merging the axis files first keeps them together.";
        }

        if (MessageBox.Show(FindForm(),
                $"This will {what}, {files} file{(files == 1 ? "" : "s")} in all, to match their videos:{Environment.NewLine}{Environment.NewLine}{list}"
                + $"{Environment.NewLine}{Environment.NewLine}You can undo this from History.",
                "Rename Scripts", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) {
            return;
        }

        SetBusy(true, "Renaming...");
        NameFixResult result;

        try {
            result = await Task.Run(() => ScriptNameFixer.Apply(chosen, OperationHistory.NewRun(HistoryRoot)));
        } finally {
            SetBusy(false);
        }

        ChangedFiles |= result.FilesRenamed > 0;

        if (result.Failures.Count > 0) {
            MessageBox.Show(FindForm(), string.Join(Environment.NewLine, result.Failures), "Rename Scripts", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Look again, so what was fixed drops out and what is left shows as it now stands.
        await FindAsync();

        SetStatus($"Fixed {result.ScriptsRenamed} script{(result.ScriptsRenamed == 1 ? "" : "s")} ({result.FilesRenamed} file{(result.FilesRenamed == 1 ? "" : "s")}). " + _lblStatus.Text,
            Theme.ForLogLevel(result.Failures.Count > 0 ? LogLevel.Warning : LogLevel.Success));
    }

    // --- Alternates ---

    private async Task FindAlternatesAsync() {
        SaveSettings();

        if (_settings.NameFix.VideoFolders.Count == 0) {
            SetStatus("Add a video folder first.", Theme.ForLogLevel(LogLevel.Warning));
            return;
        }

        ScriptNameFixSettings fix = _settings.NameFix.Clone();
        IReadOnlyCollection<string> extensions = _settings.VideoExtensions;
        ScriptAlternate[] known = [.. _settings.Player.Alternates];

        SetBusy(true, "Looking for other versions of your scripts...");

        try {
            NameFixPlan plan = await Task.Run(() => AlternateScriptFinder.Find(fix, known, extensions));
            SetMode(ListMode.Alternates, plan.Warnings);
            Fill(plan);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            SetStatus($"Could not read the folders: {ex.Message}", Theme.ForLogLevel(LogLevel.Error));
        } finally {
            SetBusy(false);
        }
    }

    /// <summary>Links the checked scripts to their videos. No file changes, and the player can undo it, so it does not ask.</summary>
    private async Task AddAlternatesAsync() {
        List<NameFixCandidate> chosen = [.. _list.CheckedItems.Cast<ListViewItem>().Select(row => row.Tag).OfType<NameFixCandidate>()];
        List<ScriptAlternate> links = [.. chosen
            .Where(candidate => _settings.Player.AddAlternate(candidate.VideoName, candidate.ScriptPath))
            .Select(candidate => new ScriptAlternate { Video = candidate.VideoName, Script = candidate.ScriptPath })];
        int added = links.Count;

        try {
            if (added > 0) OperationHistory.LogAlternates(OperationHistory.NewRun(HistoryRoot), links);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ShowText("Add Alternates", "The alternates were added, but that could not be written to the history:", [ex.Message]);
        }

        // Look again, so those added drop out.
        await FindAlternatesAsync();
        SetStatus($"Added {added} alternate{(added == 1 ? "" : "s")}. Pick between a video's scripts in the player with the Script button or V. " + _lblStatus.Text,
            Theme.ForLogLevel(LogLevel.Success));
    }

    // --- Duplicate videos ---

    private IReadOnlyList<DuplicateGroup> _duplicates = [];

    /// <summary>The one to keep in each group: the first, unless the user picked another.</summary>
    private readonly Dictionary<DuplicateGroup, PlayerItem> _keep = [];

    private string[] LibraryFolders => [.. _settings.NameFix.VideoFolders, .. _settings.NameFix.ScriptFolders, .. _settings.Player.VideoFolders, .. _settings.Player.ScriptFolders];

    private async Task FindDuplicatesAsync() {
        SaveSettings();

        if (_settings.NameFix.VideoFolders.Count == 0) {
            SetStatus("Add a video folder first.", Theme.ForLogLevel(LogLevel.Warning));
            return;
        }

        ScriptNameFixSettings fix = _settings.NameFix.Clone();
        PlayerSettings player = _settings.Player.Clone();
        IReadOnlyCollection<string> extensions = _settings.VideoExtensions;

        SetBusy(true, "Looking for videos that are the same...");

        try {
            DuplicatePlan plan = await Task.Run(() => DuplicateVideoFinder.FindAsync(fix, player, extensions));
            SetMode(ListMode.Duplicates, []);
            _duplicates = plan.Groups;
            _keep.Clear();
            FillDuplicates(chosen: []);

            // The user means the whole library, and these folders may be only a part of it.
            string[] unsearched = [.. player.VideoFolders.Where(folder => !DuplicateVideoFinder.IsInside(folder, fix.VideoFolders))];
            int copies = plan.Groups.Sum(group => group.Videos.Count - 1);
            string missing = plan.MissingFolders.Count > 0 ? $" Not found: {string.Join(", ", plan.MissingFolders)}." : string.Empty;
            SetStatus((copies == 0
                    ? "No two videos are the same."
                    : $"{copies:N0} extra cop{(copies == 1 ? "y" : "ies")} of {plan.Groups.Count:N0} video{(plan.Groups.Count == 1 ? "" : "s")}, "
                      + $"{SizeOf(plan.Groups.Sum(group => (group.Videos.Count - 1) * group.Bytes))} in all. Check the ones to remove.") + missing
                + (unsearched.Length > 0 ? $" Not searched, but in your library: {string.Join(", ", unsearched)}. Add it to the video folders to include it." : string.Empty),
                plan.MissingFolders.Count + unsearched.Length > 0 ? Theme.ForLogLevel(LogLevel.Warning) : Theme.MutedText);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            SetStatus($"Could not read the folders: {ex.Message}", Theme.ForLogLevel(LogLevel.Error));
        } finally {
            SetBusy(false);
        }
    }

    private static string SizeOf(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / (double)(1L << 20):0} MB";

    /// <summary>A video's name, with the folder it is in when the other has the same name.</summary>
    private static string NameIn(PlayerItem video, PlayerItem other) => string.Equals(video.Name, other.Name, StringComparison.OrdinalIgnoreCase)
        ? $"{video.Name}  (in {Path.GetDirectoryName(video.VideoPath)})"
        : video.Name;

    private PlayerItem KeptOf(DuplicateGroup group) => _keep.GetValueOrDefault(group, group.Videos[0]);

    private void FillDuplicates(HashSet<string> chosen) {
        _checking = true;
        _list.BeginUpdate();
        _list.Items.Clear();

        foreach (DuplicateGroup group in _duplicates) {
            PlayerItem keep = KeptOf(group);

            foreach (DuplicateCandidate candidate in DuplicateVideoFinder.Plan(group, keep, group.Videos.Where(video => video != keep), _settings.Player, LibraryFolders)) {
                string scripts = candidate.Alternates.Count switch {
                    0 => candidate.Remove.Versions.Count == 0 ? "No script" : "Same script",
                    1 => "Adds 1 alternate",
                    int count => $"Adds {count} alternates"
                };

                var row = new ListViewItem([NameIn(candidate.Remove, keep), NameIn(keep, candidate.Remove), candidate.Warnings.Count > 0 ? $"\u26A0 {scripts}" : scripts, candidate.Problem is null ? SizeOf(group.Bytes) : "Blocked"]) {
                    Tag = candidate,
                    UseItemStyleForSubItems = false,
                    Checked = candidate.Problem is null && chosen.Contains(candidate.Remove.VideoPath),
                    ToolTipText = string.Join(Environment.NewLine, [
                        .. candidate.Problem is { } problem ? [problem, string.Empty] : Array.Empty<string>(),
                        .. candidate.Warnings.Count > 0 ? [.. candidate.Warnings, string.Empty] : Array.Empty<string>(),
                        "Remove:", $"    {candidate.Remove.VideoPath}",
                        .. candidate.Scripts.Select(path => $"    + {Path.GetFileName(path)}, which the kept video has the same of"),
                        "Keep:", $"    {keep.VideoPath}",
                        .. candidate.Alternates.Count > 0 ? ["Added to it as alternates:", .. candidate.Alternates.Select(path => $"    {path}")] : Array.Empty<string>()
                    ])
                };

                row.SubItems[MatchColumn].ForeColor = candidate.Warnings.Count > 0 ? Theme.ForLogLevel(LogLevel.Warning) : candidate.Alternates.Count > 0 ? Theme.Success : Theme.MutedText;
                if (candidate.Problem is not null) row.SubItems[ActionColumn].ForeColor = Theme.MissingValue;
                _list.Items.Add(row);
            }
        }

        _list.EndUpdate();
        _checking = false;
        UpdateApply();
    }

    /// <summary>Keeps the video of the selected row, and removes the one it was to give way to.</summary>
    private void KeepOther() {
        if (_busy || _list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not DuplicateCandidate candidate) return;

        HashSet<string> chosen = [.. _list.CheckedItems.Cast<ListViewItem>().Select(row => ((DuplicateCandidate)row.Tag!).Remove.VideoPath)];
        int top = _list.SelectedIndices[0];

        // The choice was about the pair, so it goes with the row.
        if (chosen.Remove(candidate.Remove.VideoPath)) chosen.Add(candidate.Keep.VideoPath);

        _keep[candidate.Group] = candidate.Remove;
        FillDuplicates(chosen);

        ListViewItem? now = _list.Items.Cast<ListViewItem>().FirstOrDefault(row => ((DuplicateCandidate)row.Tag!).Remove == candidate.Keep) ?? _list.Items[Math.Min(top, _list.Items.Count - 1)];
        now.Selected = true;
        now.Focused = true;
        now.EnsureVisible();
    }

    private void CompareOrSwap() {
        if (_mode == ListMode.Duplicates) KeepOther();
        else Compare();
    }

    private async Task RemoveDuplicatesAsync() {
        // Worked out again for just those checked: one left alone keeps its scripts to itself.
        List<DuplicateCandidate> chosen = [.. _list.CheckedItems.Cast<ListViewItem>().Select(row => (DuplicateCandidate)row.Tag!)
            .GroupBy(candidate => candidate.Group)
            .SelectMany(group => DuplicateVideoFinder.Plan(group.Key, KeptOf(group.Key), group.Select(candidate => candidate.Remove), _settings.Player, LibraryFolders))
            .Where(candidate => candidate.Problem is null)];
        if (chosen.Count == 0) return;

        int alternates = chosen.Sum(candidate => candidate.Alternates.Count);
        string list = string.Join(Environment.NewLine, chosen.Take(12).Select(candidate => $"  {NameIn(candidate.Remove, candidate.Keep)}  (keeps {NameIn(candidate.Keep, candidate.Remove)})"))
                      + (chosen.Count > 12 ? $"{Environment.NewLine}  ...and {chosen.Count - 12} more" : string.Empty);
        string holding = string.Join(Environment.NewLine, chosen.Select(candidate => $"  {candidate.Holding}").Distinct(StringComparer.OrdinalIgnoreCase));

        if (MessageBox.Show(FindForm(),
                $"This will take {chosen.Count} extra cop{(chosen.Count == 1 ? "y" : "ies")} ({SizeOf(chosen.Sum(candidate => candidate.Group.Bytes))}) out of your library:{Environment.NewLine}{Environment.NewLine}{list}"
                + (alternates > 0 ? $"{Environment.NewLine}{Environment.NewLine}{alternates} different script{(alternates == 1 ? "" : "s")} will be added to the kept videos as alternates." : string.Empty)
                + $"{Environment.NewLine}{Environment.NewLine}They are moved, not deleted, to:{Environment.NewLine}{holding}"
                + $"{Environment.NewLine}{Environment.NewLine}To free the space, delete that folder yourself once you are happy. Until then you can undo this from History. "
                + "Each copy is compared in full first, which can take several minutes.",
                "Remove Duplicate Videos", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) {
            return;
        }

        string run = OperationHistory.NewRun(HistoryRoot);
        var failures = new List<string>();
        int removed = 0, number = 0;
        using var cancel = new CancellationTokenSource();
        _removing = cancel;
        SetBusy(true);
        _btnCancel.Enabled = true;
        _btnCancel.Visible = true;

        try {
            foreach (DuplicateCandidate candidate in chosen) {
                number++;
                SetStatus($"Checking and removing {number:N0} of {chosen.Count:N0}: {candidate.Remove.Name}", Theme.MutedText);

                try {
                    await Task.Run(() => DuplicateVideoFinder.RemoveAsync(candidate, run, number, cancel.Token));
                    removed++;

                    try {
                        DuplicateVideoFinder.TakeOver(candidate, _settings.Player, run, number);
                    } finally {
                        // At once, so that nothing saves the lists as they were over it.
                        _libraryEdited();
                    }
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    failures.Add($"{candidate.Remove.Name}: {ex.Message}");
                }
            }
        } catch (OperationCanceledException) {
            // Those done so far stay done, and are in the history.
        } finally {
            _removing = null;
            _btnCancel.Visible = false;
            SetBusy(false);
            ChangedFiles |= removed > 0;
        }

        if (failures.Count > 0) ShowText("Remove Duplicate Videos", "These had a problem:", failures);

        await FindDuplicatesAsync();
        SetStatus($"Removed {removed:N0} extra cop{(removed == 1 ? "y" : "ies")}{(cancel.IsCancellationRequested ? " before you cancelled" : string.Empty)}. " + _lblStatus.Text,
            Theme.ForLogLevel(failures.Count > 0 ? LogLevel.Warning : LogLevel.Success));
    }

    // --- History ---

    private static string HistoryRoot => OperationHistory.DefaultRoot;

    private async Task ShowHistoryAsync() {
        string old = MergeOptions.ResolvePath(ScriptAxisMerger.OldBackupFolderName);

        if (Directory.Exists(old)) {
            SetBusy(true, "Moving the history out of the app's folder...");

            try {
                int moved = await Task.Run(() => OperationHistory.MoveOld(old, HistoryRoot));
                SetStatus(moved > 0 ? $"Moved the backups of {moved} earlier run{(moved == 1 ? "" : "s")} to {HistoryRoot}." : string.Empty, Theme.MutedText);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                SetStatus($"Some earlier runs are still in {old}: {ex.Message}", Theme.ForLogLevel(LogLevel.Warning));
            } finally {
                SetBusy(false);
            }
        }

        using var history = new OperationHistoryForm(HistoryRoot, _settings.Player);
        history.ShowDialog(FindForm());
        if (!history.Changed) return;

        // What is listed was found before the undo.
        ChangedFiles = true;
        _libraryEdited();
        _list.Items.Clear();
        UpdateApply();
        SetStatus("Undone. Search again to see things as they are now.", Theme.MutedText);
    }

    // --- Merging axis files ---

    private void SetMode(ListMode mode, IReadOnlyList<string> warnings) {
        _mode = mode;
        bool duplicates = mode == ListMode.Duplicates;
        _list.Columns[VideoColumn].Text = duplicates ? "Remove" : "Video";
        _list.Columns[ScriptColumn].Text = duplicates ? "Keep" : "Script";
        _list.Columns[MatchColumn].Text = duplicates ? "Scripts" : _merging ? "Axis files" : "Match";
        _list.Columns[ActionColumn].Text = duplicates ? "Size" : "Action";
        _btnCompare.Text = duplicates ? "Keep the Other" : _merging ? "View Script..." : "Compare...";
        _toolTip.SetToolTip(_btnCompare, duplicates
            ? "Keeps the selected row's video, and removes the other one instead."
            : "Plays the selected video over the suggested script, with the length of each, to check that they match. Double-clicking a row does the same.");

        _warnings = warnings;
        _btnWarnings.Text = $"Warnings ({warnings.Count:N0})...";
        _btnWarnings.Visible = warnings.Count > 0;
    }

    private async Task FindAxesAsync() {
        SaveSettings();

        if (_settings.NameFix.VideoFolders.Count == 0 && _settings.NameFix.ScriptFolders.Count == 0) {
            SetStatus("Add a video or funscript folder first.", Theme.ForLogLevel(LogLevel.Warning));
            return;
        }

        ScriptNameFixSettings fix = _settings.NameFix.Clone();
        IReadOnlyCollection<string> extensions = _settings.VideoExtensions;

        SetBusy(true, "Looking for axis files...");

        try {
            AxisMergePlan plan = await Task.Run(() => ScriptAxisMerger.Find(fix, extensions));
            SetMode(ListMode.Merge, plan.Warnings);
            FillAxes(plan);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            SetStatus($"Could not read the folders: {ex.Message}", Theme.ForLogLevel(LogLevel.Error));
        } finally {
            SetBusy(false);
        }
    }

    private void FillAxes(AxisMergePlan plan) {
        _checking = true;
        _list.BeginUpdate();
        _list.Items.Clear();

        foreach (AxisMergeCandidate candidate in plan.Candidates) {
            string video = candidate.VideoPaths.Count > 0 ? Path.GetFileNameWithoutExtension(candidate.VideoPaths[0]) : "(no video)";
            string action = candidate.Problem is not null ? "Blocked" : candidate.Warnings.Count > 0 ? "⚠ Merge" : "Merge";

            var row = new ListViewItem([video, candidate.ScriptName, string.Join(", ", candidate.Axes.Select(axis => FunscriptAxisMap.AliasOf(axis.Axis))), action]) {
                Tag = candidate,
                UseItemStyleForSubItems = false,
                Checked = candidate is { NeedsReview: false, Problem: null },
                ToolTipText = string.Join(Environment.NewLine, [
                    .. candidate.Problem is { } problem ? [problem, string.Empty] : Array.Empty<string>(),
                    .. candidate.Warnings.Count > 0 ? [.. candidate.Warnings, string.Empty] : Array.Empty<string>(),
                    candidate.MainPath,
                    .. candidate.Axes.Select(axis => $"    + {axis.Path}")
                ])
            };

            if (candidate.VideoPaths.Count == 0) row.SubItems[VideoColumn].ForeColor = Theme.MutedText;
            row.SubItems[ActionColumn].ForeColor = candidate.Problem is not null ? Theme.MissingValue
                : candidate.Warnings.Count > 0 ? Theme.ForLogLevel(LogLevel.Warning) : Theme.Text;

            _list.Items.Add(row);
        }

        _list.EndUpdate();
        _checking = false;

        int warned = plan.Candidates.Count(candidate => candidate.Warnings.Count > 0 || candidate.Problem is not null);
        string missing = plan.MissingFolders.Count > 0 ? $" Not found: {string.Join(", ", plan.MissingFolders)}." : string.Empty;

        SetStatus((plan.Candidates.Count == 0
                ? "No separate axis files to merge."
                : $"{plan.Candidates.Count:N0} script{(plan.Candidates.Count == 1 ? "" : "s")} with separate axis files."
                  + (warned > 0 ? $" {warned:N0} with a warning: point at the row to read it." : string.Empty)) + missing,
            plan.MissingFolders.Count > 0 ? Theme.ForLogLevel(LogLevel.Warning) : Theme.MutedText);

        UpdateApply();
    }

    /// <summary>Shows the main script with the axes it would get.</summary>
    private void ViewMerge() {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not AxisMergeCandidate candidate) return;

        _viewScript(candidate.Scene);
    }

    private async Task MergeAsync() {
        List<AxisMergeCandidate> chosen = [.. _list.CheckedItems.Cast<ListViewItem>().Select(row => row.Tag).OfType<AxisMergeCandidate>()];
        if (chosen.Count == 0) return;

        int files = chosen.Sum(candidate => candidate.Axes.Count);
        int warned = chosen.Count(candidate => candidate.Warnings.Count > 0);

        string list = string.Join(Environment.NewLine, chosen.Take(12).Select(candidate => $"  {candidate.ScriptName}  +  {string.Join(", ", candidate.Axes.Select(axis => FunscriptAxisMap.AliasOf(axis.Axis)))}"))
                      + (chosen.Count > 12 ? $"{Environment.NewLine}  ...and {chosen.Count - 12} more" : string.Empty)
                      + (warned > 0 ? $"{Environment.NewLine}{Environment.NewLine}Warning: {warned} of these {(warned == 1 ? "has" : "have")} a warning. Point at the row to read it." : string.Empty);

        if (MessageBox.Show(FindForm(),
                $"This will merge {files} axis file{(files == 1 ? "" : "s")} into {chosen.Count} main script{(chosen.Count == 1 ? "" : "s")}:{Environment.NewLine}{Environment.NewLine}{list}"
                + $"{Environment.NewLine}{Environment.NewLine}The separate axis files are removed. They and the main scripts as they are now are kept, and you can undo this from History."
                + $"{Environment.NewLine}{Environment.NewLine}A player that reads only separate axis files will no longer find these axes.",
                "Merge Axis Files", MessageBoxButtons.OKCancel, warned > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.OK) {
            return;
        }

        SetBusy(true, "Merging...");
        AxisMergeResult result;

        try {
            result = await Task.Run(() => ScriptAxisMerger.Apply(chosen, HistoryRoot));
        } finally {
            SetBusy(false);
        }

        ChangedFiles |= result.ScriptsMerged > 0;

        if (result.Failures.Count > 0) ShowText("Merge Axis Files", "Not merged:", result.Failures);

        await FindAxesAsync();

        SetStatus($"Merged {result.AxesMerged} axis file{(result.AxesMerged == 1 ? "" : "s")} into {result.ScriptsMerged} script{(result.ScriptsMerged == 1 ? "" : "s")}. " + _lblStatus.Text,
            Theme.ForLogLevel(result.Failures.Count > 0 ? LogLevel.Warning : LogLevel.Success));
    }

    private void ShowWarnings() => ShowText("Warnings", _merging
        ? "These axis files are left as they are:"
        : "These sets of scripts are incomplete. Find Axis Files may be able to place the axis files:", _warnings);

    /// <summary>A list too long for a message box, in a window that scrolls and can be copied from.</summary>
    private void ShowText(string title, string heading, IReadOnlyList<string> lines) {
        using var window = new Form {
            Text = title,
            Size = new Size(1000, 520),
            Icon = AppIcon.Window,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            ShowInTaskbar = false,
            BackColor = Theme.Window,
            ForeColor = Theme.Text,
            Padding = new Padding(10)
        };

        var text = new TextBox {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Well,
            ForeColor = Theme.Text,
            Text = string.Join(Environment.NewLine, lines)
        };
        var close = new ThemeButton { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        var bar = new BarPanel(DockStyle.Bottom);
        bar.Controls.Add(close);

        window.Controls.Add(text);
        window.Controls.Add(new Label { Text = heading, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 8) });
        window.Controls.Add(bar);
        window.CancelButton = close;
        window.ActiveControl = close;
        window.ShowDialog(FindForm());
    }

    private void SetBusy(bool busy, string? status = null) {
        _busy = busy;
        _btnFind.Enabled = !busy;
        _btnFindAxes.Enabled = !busy;
        _btnFindAlternates.Enabled = !busy;
        _btnFindDuplicates.Enabled = !busy;
        _btnHistory.Enabled = !busy;
        _btnWarnings.Enabled = !busy;
        _list.Enabled = !busy;
        UpdateApply();
        if (status is not null) SetStatus(status, Theme.MutedText);
    }

    private void SetStatus(string text, Color colour) {
        _lblStatus.Text = text;
        _lblStatus.ForeColor = colour;
    }

    private void ShowInFolder(string path) {
        if (!File.Exists(path)) return;

        try {
            using Process? process = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));
        } catch (Win32Exception ex) {
            SetStatus($"Could not open the folder: {ex.Message}", Theme.ForLogLevel(LogLevel.Warning));
        }
    }
}
