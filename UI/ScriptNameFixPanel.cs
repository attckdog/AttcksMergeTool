using System.ComponentModel;
using System.Diagnostics;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// The Fix Script Names tool: finds scripts whose names are close to a video with no script,
/// such as one with "1080p" or "AV1" on the end, and renames them to match once checked.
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

    private readonly AppSettings _settings;

    private readonly FolderListEditor _videoFolders = new() { Dock = DockStyle.Fill, Height = 80 };
    private readonly FolderListEditor _scriptFolders = new() { Dock = DockStyle.Fill, Height = 80 };
    private readonly FolderListEditor _skipFolders = new() { Dock = DockStyle.Fill, Height = 80 };
    private readonly CheckBox _chkSubfolders = new() { Text = "Include subfolders", AutoSize = true, Checked = true, Margin = new Padding(0, 4, 6, 6) };

    private readonly Button _btnFind = NewButton("Find Matches", Theme.PrimaryAction);
    private readonly Button _btnApply = NewButton("Rename Checked", Theme.ConfirmAction);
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

    private readonly ToolTip _toolTip = new() { AutoPopDelay = 15000, InitialDelay = 400 };

    private NameFixPlan? _plan;
    private bool _busy;

    /// <summary>Set while rows are checked in code, so that is not taken as the user choosing.</summary>
    private bool _checking;

    public ScriptNameFixPanel(AppSettings settings) {
        _settings = settings;
        Dock = DockStyle.Fill;

        BuildUi();
        LoadSettings();
    }

    /// <summary>Whether any script was renamed or copied, which the caller may want to rescan for.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ChangedFiles { get; private set; }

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
            Text = "Finds videos with no script whose name is close to a script that belongs to no video, such as "
                   + "\"Scene 1080p.mp4\" and \"Scene.funscript\", and renames the script, with its axis files, to "
                   + "match. Videos are never renamed. Where the script is already used by another video that "
                   + "differs only by tags, such as a second encode, it is copied instead.",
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
        _chkSubfolders.Margin = new Padding(0, 9, 18, 0);
        actions.Controls.AddRange([_chkSubfolders, _btnFind, _btnApply]);

        int actionsRow = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(actions, 0, actionsRow);
        grid.SetColumnSpan(actions, 2);

        int statusRow = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _lblStatus.Margin = new Padding(0, 2, 0, 6);
        _lblStatus.MaximumSize = new Size(LogicalToDeviceUnits(930), 0);
        grid.Controls.Add(_lblStatus, 0, statusRow);
        grid.SetColumnSpan(_lblStatus, 2);

        _btnFind.Click += async (_, _) => await FindAsync();
        _btnApply.Click += async (_, _) => await ApplyAsync();
        _btnApply.Enabled = false;

        _list.BackColor = Theme.Well;
        _list.ForeColor = Theme.Text;
        _list.Columns.Add("Video", 380);
        _list.Columns.Add("Script", 380);
        _list.Columns.Add("Match", 200);
        _list.Columns.Add("Action", 260);
        _list.Resize += (_, _) => SizeColumns();
        _list.DrawColumnHeader += DrawHeader;
        _list.DrawItem += (_, e) => e.DrawDefault = true;
        _list.DrawSubItem += (_, e) => e.DrawDefault = true;
        _list.ItemCheck += (_, e) => {
            // A rename that cannot be made is shown, but cannot be chosen.
            if (!_checking && _list.Items[e.Index].Tag is NameFixCandidate { Conflict: not null }) e.NewValue = CheckState.Unchecked;
        };
        _list.ItemChecked += (_, e) => OnChecked(e.Item);
        _list.ContextMenuStrip = BuildMenu();

        _toolTip.SetToolTip(_btnFind, "Lists the suggestions. Nothing is changed until you click Rename Checked.");
        _toolTip.SetToolTip(_btnApply, $"Renames or copies the checked scripts and writes each change to {ScriptNameFixer.LogFileName} beside the app, so it can be undone by hand.");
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

        float[] shares = [0.37F, 0.37F, 0.16F, 0.10F];
        for (int i = 0; i < shares.Length; i++) _list.Columns[i].Width = (int)(width * shares[i]);
    }

    private ContextMenuStrip BuildMenu() {
        var menu = new ContextMenuStrip { ShowImageMargin = false, BackColor = Theme.Toolbar, ForeColor = Theme.Text, Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()) };
        var video = new ToolStripMenuItem("Show Video in Folder");
        var script = new ToolStripMenuItem("Show Script in Folder");

        video.Click += (_, _) => {
            if (Selected is { } candidate) ShowInFolder(candidate.VideoPaths[0]);
        };

        script.Click += (_, _) => {
            if (Selected is { } candidate) ShowInFolder(candidate.ScriptPath);
        };

        menu.Items.AddRange([video, script]);
        menu.Opening += (_, e) => e.Cancel = Selected is null;

        return menu;
    }

    private NameFixCandidate? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as NameFixCandidate : null;

    private void DrawHeader(object? sender, DrawListViewColumnHeaderEventArgs e) {
        using var background = new SolidBrush(Theme.Toolbar);
        e.Graphics.FillRectangle(background, e.Bounds);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text, _list.Font, Rectangle.Inflate(e.Bounds, -4, 0), Theme.MutedText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    private static Button NewButton(string caption, Color background) => new() {
        Text = caption,
        AutoSize = true,
        ForeColor = Color.White,
        BackColor = background,
        FlatStyle = FlatStyle.Flat,
        Margin = new Padding(0, 4, 6, 4),
        Padding = new Padding(10, 4, 10, 4)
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
            _plan = await Task.Run(() => ScriptNameFixer.Find(fix, extensions));
            Fill(_plan);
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
                    .. candidate.IsCopy ? [$"Copied: \"{candidate.CopyFor}\" keeps using this script too.", string.Empty] : Array.Empty<string>(),
                    .. candidate.VideoPaths,
                    string.Empty,
                    .. candidate.Renames.Select(rename => $"{rename.From}{Environment.NewLine}    -> {Path.GetFileName(rename.To)}")
                ])
            };

            row.SubItems[ActionColumn].ForeColor = candidate.Conflict is not null ? Theme.MissingValue : candidate.IsCopy ? Theme.Link : Theme.Text;
            row.SubItems[MatchColumn].ForeColor = candidate.Score >= 95 ? Color.LimeGreen : Theme.MutedText;
            if (candidate.Renames.Count > 1) row.SubItems[ScriptColumn].Text += $"  (+{candidate.Renames.Count - 1} axis file{(candidate.Renames.Count == 2 ? "" : "s")})";

            _list.Items.Add(row);
        }

        CheckObviousOnes();

        _list.EndUpdate();
        _checking = false;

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
            if (row == changed || !row.Checked || row.Tag is not NameFixCandidate other) continue;

            bool sameVideo = string.Equals(other.VideoName, chosen.VideoName, StringComparison.OrdinalIgnoreCase);
            bool sameScript = !chosen.IsCopy && !other.IsCopy && string.Equals(other.ScriptPath, chosen.ScriptPath, StringComparison.OrdinalIgnoreCase);

            if (sameVideo || sameScript) row.Checked = false;
        }

        _checking = false;
        UpdateApply();
    }

    private void UpdateApply() {
        int count = _list.CheckedItems.Count;
        _btnApply.Text = count > 0 ? $"Rename Checked ({count})" : "Rename Checked";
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

        if (MessageBox.Show(FindForm(),
                $"This will {what}, {files} file{(files == 1 ? "" : "s")} in all, to match their videos:{Environment.NewLine}{Environment.NewLine}{list}"
                + $"{Environment.NewLine}{Environment.NewLine}Every change is written to {ScriptNameFixer.LogFileName}.",
                "Fix Script Names", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) {
            return;
        }

        SetBusy(true, "Renaming...");
        NameFixResult result;

        try {
            string log = MergeOptions.ResolvePath(ScriptNameFixer.LogFileName);
            result = await Task.Run(() => ScriptNameFixer.Apply(chosen, log));
        } finally {
            SetBusy(false);
        }

        ChangedFiles |= result.FilesRenamed > 0;

        if (result.Failures.Count > 0) {
            MessageBox.Show(FindForm(), string.Join(Environment.NewLine, result.Failures), "Fix Script Names", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Look again, so what was fixed drops out and what is left shows as it now stands.
        await FindAsync();

        SetStatus($"Fixed {result.ScriptsRenamed} script{(result.ScriptsRenamed == 1 ? "" : "s")} ({result.FilesRenamed} file{(result.FilesRenamed == 1 ? "" : "s")}). " + _lblStatus.Text,
            Theme.ForLogLevel(result.Failures.Count > 0 ? LogLevel.Warning : LogLevel.Success));
    }

    private void SetBusy(bool busy, string? status = null) {
        _busy = busy;
        _btnFind.Enabled = !busy;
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
