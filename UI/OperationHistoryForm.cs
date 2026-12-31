using System.Diagnostics;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>What Bulk Operations has done, run by run, with the files of each and a way to undo them.</summary>
internal sealed class OperationHistoryForm : Form
{
    private readonly string _root;
    private readonly PlayerSettings _player;

    private readonly ListView _runs = NewList(multiSelect: false);
    private readonly ListView _items = NewList(multiSelect: true);
    private readonly Label _lblFiles = new() { Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, ForeColor = Theme.MutedText };
    private readonly Label _lblStatus = new() { AutoSize = true, ForeColor = Theme.MutedText, Margin = new Padding(12, 2, 12, 2) };

    private readonly Button _btnUndoRun = new ThemeButton { Text = "Undo Whole Run...", AutoSize = true };
    private readonly Button _btnUndoItems = new ThemeButton { Text = "Undo Selected...", AutoSize = true };
    private readonly Button _btnFolder = new ThemeButton { Text = "Open Folder", AutoSize = true };
    private readonly Button _btnClose = new ThemeButton { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };

    private readonly Tips _toolTip = new();

    private bool _busy;
    private int _showing;

    /// <param name="player">Where alternates are linked, which undoing one changes.</param>
    public OperationHistoryForm(string root, PlayerSettings player) {
        _root = root;
        _player = player;
        BuildUi();
    }

    /// <summary>Whether anything was undone.</summary>
    public bool Changed { get; private set; }

    private OperationRun? Run => _runs.SelectedItems.Count > 0 ? (OperationRun)_runs.SelectedItems[0].Tag! : null;

    private static ListView NewList(bool multiSelect) => new DoubleBufferedListView {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = multiSelect,
        HideSelection = false,
        OwnerDraw = true,
        ShowItemToolTips = true,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Theme.Well,
        ForeColor = Theme.Text
    };

    private void BuildUi() {
        Text = "Bulk Operations History";
        Size = new Size(1150, 760);
        MinimumSize = new Size(800, 500);
        Icon = AppIcon.Window;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        SetUp(_runs, [("When", 0.24F), ("Operation", 0.26F), ("Changed", 0.3F), ("State", 0.2F)]);
        SetUp(_items, [("Name", 0.45F), ("Files", 0.12F), ("Undo", 0.43F)]);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10) };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(84)));
        body.Controls.Add(_runs, 0, 0);
        body.Controls.Add(_items, 0, 1);
        body.Controls.Add(_lblFiles, 0, 2);

        // Filled from the right.
        var bar = new BarPanel(DockStyle.Bottom);
        bar.Controls.AddRange([_btnClose, _btnFolder, _btnUndoRun, _btnUndoItems, _lblStatus]);

        Controls.Add(body);
        Controls.Add(bar);
        CancelButton = _btnClose;

        _toolTip.SetToolTip(_btnUndoItems, "Undoes only the rows selected in the lower list. Any changed since are left alone.");
        _toolTip.SetToolTip(_btnUndoRun, "Undoes everything in the selected run. Any changed since are left alone.");
        _toolTip.SetToolTip(_btnFolder, "Opens the folder with this run's record, and the backups kept by a merge.");
        Disposed += (_, _) => _toolTip.Dispose();

        _runs.SelectedIndexChanged += async (_, _) => await ShowRunAsync();
        _items.SelectedIndexChanged += (_, _) => UpdateButtons();
        _btnFolder.Click += (_, _) => OpenFolder();
        _btnUndoItems.Click += async (_, _) => await UndoAsync([.. _items.SelectedItems.Cast<ListViewItem>().Select(row => (OperationItem)row.Tag!)]);
        _btnUndoRun.Click += async (_, _) => await UndoAsync([.. Run!.Items.Where(item => !item.Undone)]);

        UpdateButtons();
    }

    private static void SetUp(ListView list, (string Caption, float Share)[] columns) {
        foreach ((string caption, _) in columns) list.Columns.Add(caption);

        list.Resize += (_, _) => {
            int width = list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
            for (int i = 0; i < columns.Length && width > 0; i++) list.Columns[i].Width = (int)(width * columns[i].Share);
        };
        list.DrawColumnHeader += (_, e) => Theme.DrawColumnHeader(e, e.Header?.Text ?? string.Empty, list.Font, inset: 4);
        list.DrawItem += (_, e) => Theme.DrawRow(e, inset: 4);
    }

    protected override async void OnShown(EventArgs e) {
        base.OnShown(e);
        await ReloadAsync();
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (_busy) e.Cancel = true;
        base.OnFormClosing(e);
    }

    private async Task ReloadAsync() {
        string? folder = Run?.Folder;
        IReadOnlyList<OperationRun> runs = await Task.Run(() => OperationHistory.Load(_root));
        if (IsDisposed) return;

        _runs.BeginUpdate();
        _runs.Items.Clear();

        foreach (OperationRun run in runs) {
            int undone = run.UndoneCount;
            string state = undone == 0 ? "Done" : undone == run.Items.Count ? "Undone" : $"{undone:N0} of {run.Items.Count:N0} undone";
            _runs.Items.Add(new ListViewItem([run.Time.ToString("g"), NameOf(run.Kind), Summary(run), state]) {
                Tag = run,
                ToolTipText = run.Folder,
                Selected = run.Folder == folder
            });
        }

        _runs.EndUpdate();

        if (_runs.Items.Count > 0 && _runs.SelectedItems.Count == 0) _runs.Items[0].Selected = true;
        if (_runs.Items.Count == 0) _lblStatus.Text = "Nothing has been done yet.";
        await ShowRunAsync();
    }

    private static string NameOf(OperationKind kind) => kind switch {
        OperationKind.MergeAxes => "Merge axis files",
        OperationKind.Rename => "Rename scripts",
        OperationKind.RemoveDuplicates => "Remove duplicate videos",
        _ => "Add alternates"
    };

    private static string Summary(OperationRun run) {
        if (run.Kind == OperationKind.RemoveDuplicates) {
            int linked = run.Items.Sum(item => item.Changes.Count(change => change.What == OperationHistory.AlternateAction));
            return $"{run.Items.Count:N0} video{(run.Items.Count == 1 ? "" : "s")}" + (linked > 0 ? $", {linked:N0} alternate{(linked == 1 ? "" : "s")} added" : string.Empty);
        }

        string scripts = $"{run.Items.Count:N0} script{(run.Items.Count == 1 ? "" : "s")}";
        if (run.Kind == OperationKind.AddAlternates) return scripts;

        int axes = run.Items.Sum(item => item.Files.Count - 1);
        return axes == 0 ? scripts : $"{scripts}, {axes:N0} axis file{(axes == 1 ? "" : "s")}";
    }

    private async Task ShowRunAsync() {
        int showing = ++_showing;
        _items.Items.Clear();
        UpdateButtons();
        if (Run is not { } run) return;

        // Looks at every file, which may be on a slow drive.
        List<(OperationItem Item, string? Problem)> rows = await Task.Run(() => run.Items.Select(item => (item, Problem(item))).ToList());
        if (IsDisposed || showing != _showing) return;

        _items.BeginUpdate();

        foreach ((OperationItem item, string? problem) in rows) {
            var row = new ListViewItem([item.Name, item.Files.Count.ToString("N0"), problem ?? "Can be undone"]) { Tag = item, UseItemStyleForSubItems = false };
            row.SubItems[2].ForeColor = problem is null ? Theme.Success : item.Undone ? Theme.MutedText : Theme.ForLogLevel(LogLevel.Warning);
            _items.Items.Add(row);
        }

        _items.EndUpdate();
        UpdateButtons();
    }

    private string? Problem(OperationItem item) {
        try {
            return OperationHistory.ProblemOf(item, _player);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return ex.Message;
        }
    }

    private void UpdateButtons() {
        int selected = _items.SelectedItems.Count;
        _btnUndoItems.Enabled = !_busy && selected > 0;
        _btnUndoRun.Enabled = !_busy && Run is { } run && run.UndoneCount < run.Items.Count;
        _btnFolder.Enabled = Run is not null;

        _lblFiles.Text = selected != 1 ? string.Empty : FilesOf((OperationItem)_items.SelectedItems[0].Tag!);
    }

    private static string FilesOf(OperationItem item) => string.Join(Environment.NewLine, item.Files.Select((file, i) => item.Action switch {
        OperationHistory.MergeAction => i == 0 ? file.From : $"    + {Path.GetFileName(file.From)}",
        OperationHistory.AlternateAction => $"{file.To}{Environment.NewLine}    for {file.From}",
        OperationHistory.DuplicateAction => i == 0
            ? $"{file.From}{Environment.NewLine}    kept: {item.Changes.FirstOrDefault(change => change.What == OperationHistory.KeptVideo).To}{Environment.NewLine}    now in: {Path.GetDirectoryName(file.To)}"
            : $"    + {Path.GetFileName(file.From)}",
        _ => $"{file.From}  ->  {Path.GetFileName(file.To)}"
    }));

    private async Task UndoAsync(List<OperationItem> chosen) {
        if (Run is not { } run || chosen.Count == 0) return;

        string what = run.Kind switch {
            OperationKind.MergeAxes => "The main scripts and their separate axis files go back to how they were before the merge. The merged scripts are kept in the history folder.",
            OperationKind.Rename => "Renamed scripts get their old names back, and copies are deleted.",
            OperationKind.RemoveDuplicates => "The removed videos go back where they were, with their scripts, and into the playlists and tags they were in. Scripts added to the video that was kept are unlinked from it.",
            _ => "The scripts are no longer offered for these videos. No file changes."
        };

        if (MessageBox.Show(this,
                $"Undo {chosen.Count:N0} change{(chosen.Count == 1 ? "" : "s")} from {run.Time:g}?{Environment.NewLine}{Environment.NewLine}{what}"
                + $"{Environment.NewLine}{Environment.NewLine}Any that have been changed since are left alone.",
                "Undo", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) {
            return;
        }

        _busy = true;
        UseWaitCursor = true;
        UpdateButtons();
        UndoResult result;

        try {
            result = await Task.Run(() => OperationHistory.Undo(run, chosen, _player));
        } finally {
            _busy = false;
            UseWaitCursor = false;
        }

        Changed |= result.Undone > 0;
        await ReloadAsync();
        _lblStatus.Text = $"Undid {result.Undone:N0} of {chosen.Count:N0}.";

        if (result.Failures.Count == 0) return;

        const int Listed = 15;
        string rest = result.Failures.Count > Listed ? $"{Environment.NewLine}...and {result.Failures.Count - Listed:N0} more" : string.Empty;
        MessageBox.Show(this, $"Left as they are:{Environment.NewLine}{Environment.NewLine}{string.Join(Environment.NewLine, result.Failures.Take(Listed))}{rest}",
            "Undo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void OpenFolder() {
        if (Run is not { } run || !Directory.Exists(run.Folder)) return;

        try {
            using Process? process = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{run.Folder}\""));
        } catch (System.ComponentModel.Win32Exception ex) {
            _lblStatus.Text = $"Could not open the folder: {ex.Message}";
        }
    }
}
