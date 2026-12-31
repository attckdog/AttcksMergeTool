using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

using LibVLCSharp.Shared;
using LibVLCSharp.WinForms;

namespace AttcksMergeTool.UI;

/// <summary>
/// Plays the video of a suggestion from Bulk Operations over the script suggested for it, with
/// the length of each, so the match can be checked by eye before anything is renamed. Steps
/// through the suggestions, and each can be checked for renaming from here.
/// </summary>
internal sealed class NameMatchPreviewForm : Form
{
    private const int SeekScale = 10_000;
    private const int KeySeekMs = 5000;

    private readonly IReadOnlyList<NameFixCandidate> _candidates;
    private readonly Func<int, bool> _isChecked;
    private readonly Action<int, bool> _setChecked;

    private readonly LibVLC _libVlc;
    private readonly LibVLCSharp.Shared.MediaPlayer _player;
    private readonly VideoView _video = new() { Dock = DockStyle.Fill, BackColor = Color.Black, Margin = new Padding(0) };
    private readonly ScriptWaveformView _scriptView = new() { Dock = DockStyle.Fill, ShowDuration = false, TabStop = false, Margin = new Padding(0, 4, 0, 0) };
    private readonly TableLayoutPanel _stage = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };

    private readonly Label _lblVideoName = NewWrapped();
    private readonly Label _lblVideoLength = NewValue();
    private readonly Label _lblScriptName = NewWrapped();
    private readonly Label _lblScriptLength = NewValue();
    private readonly Label _lblVerdict = NewValue();

    /// <summary>Axis files the rename would not take along or, for an alternate, the scripts the video has.</summary>
    private readonly Label _lblLeftBehind = NewWrapped();
    private readonly Label _lblScore = NewValue();
    private readonly Label _lblFactors = NewWrapped();

    /// <summary>Picks between files when several videos have the name, all of which the rename would pair.</summary>
    private readonly ComboBox _cboFile = new() {
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 2, 0, 2)
    };

    private readonly Button _btnPlay = new ThemeButton { Text = "Pause", AutoSize = true, BackColor = Theme.PrimaryAction, Anchor = AnchorStyles.Left };
    private readonly Label _lblTime = new() { AutoSize = true, Anchor = AnchorStyles.Left, Font = Theme.LogFont, Margin = new Padding(8, 2, 8, 2) };
    private readonly ThemeSlider _seek = new() { Maximum = SeekScale, Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = "Position" };
    private readonly ThemeSlider _volume = new() { Maximum = 100, Anchor = AnchorStyles.Left, AccessibleName = "Volume" };

    private readonly Button _btnPrevious = new ThemeButton { Text = "Previous Match", AutoSize = true };
    private readonly Button _btnNext = new ThemeButton { Text = "Next Match", AutoSize = true };
    private readonly Button _btnClose = new ThemeButton { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly CheckBox _chkUse = new() { AutoSize = true, Margin = new Padding(12, 2, 12, 2) };
    private readonly Label _lblPosition = new() { AutoSize = true, ForeColor = Theme.MutedText, Margin = new Padding(12, 2, 12, 2) };

    private readonly Tips _toolTip = new();
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 50 };

    private Media? _media;
    private ScriptOverview? _overview;
    private CancellationTokenSource? _loading;
    private int _videoMs;
    private bool _failed;
    private bool _seeking;
    private bool _filling;
    private bool _disposed;

    /// <param name="start">Which of <paramref name="candidates"/> to open on.</param>
    /// <param name="isChecked">Whether the suggestion at an index is checked in the list.</param>
    /// <param name="setChecked">Checks or clears it there.</param>
    public NameMatchPreviewForm(
        IReadOnlyList<NameFixCandidate> candidates, int start, Func<int, bool> isChecked, Action<int, bool> setChecked, int volume) {
        _candidates = candidates;
        _isChecked = isChecked;
        _setChecked = setChecked;
        CurrentIndex = start;

        Core.Initialize();
        _libVlc = new LibVLC("--no-video-title-show");
        _player = new LibVLCSharp.Shared.MediaPlayer(_libVlc) {
            EnableHardwareDecoding = true,
            EnableKeyInput = false,
            EnableMouseInput = false,
            Volume = volume
        };
        _player.EncounteredError += (_, _) => _failed = true;
        _video.MediaPlayer = _player;
        _volume.Value = volume;

        BuildUi();
    }

    /// <summary>The suggestion on show, or last on show.</summary>
    public int CurrentIndex { get; private set; }

    public int PlayerVolume => _volume.Value;

    private NameFixCandidate Current => _candidates[CurrentIndex];

    // --- Layout ---

    private static Label NewValue() => new() {
        AutoSize = true,
        // The top, level with the first of several names beside it.
        Anchor = AnchorStyles.Left | AnchorStyles.Top,
        UseMnemonic = false,
        Margin = new Padding(0, 2, 16, 2)
    };

    /// <summary>A label as wide as its column, so a long name wraps rather than running off the edge.</summary>
    private static Label NewWrapped() {
        Label label = NewValue();
        label.Anchor |= AnchorStyles.Right;
        return label;
    }

    private void BuildUi() {
        Rectangle screen = Screen.FromPoint(Cursor.Position).WorkingArea;

        Text = "Compare Video and Script";
        Size = new Size(Math.Min(1500, screen.Width), Math.Min(1000, screen.Height));
        MinimumSize = new Size(800, 560);
        Icon = AppIcon.Window;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        _stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _stage.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _stage.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(90)));
        _stage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _stage.Controls.Add(_video, 0, 0);
        _stage.Controls.Add(_scriptView, 0, 1);
        _stage.Controls.Add(BuildTransport(), 0, 2);
        _stage.Resize += (_, _) => FitScriptRow();

        // Filled from the right.
        var bar = new BarPanel(DockStyle.Bottom);
        bar.Controls.AddRange([_btnClose, _btnNext, _btnPrevious, _lblPosition, _chkUse]);

        Controls.Add(_stage);
        Controls.Add(BuildHeader());
        Controls.Add(bar);
        CancelButton = _btnClose;

        _scriptView.TimeClicked += SeekTo;
        _btnPrevious.Click += (_, _) => ShowMatch(CurrentIndex - 1);
        _btnNext.Click += (_, _) => ShowMatch(CurrentIndex + 1);
        _chkUse.CheckedChanged += (_, _) => {
            if (!_filling) _setChecked(CurrentIndex, _chkUse.Checked);
        };
        _cboFile.SelectedIndexChanged += (_, _) => {
            if (!_filling) PlayFile(0);
        };
        _uiTimer.Tick += (_, _) => UpdateTransport();

        _toolTip.SetToolTip(_btnPlay, "Play or pause. (Space)");
        _toolTip.SetToolTip(_btnPrevious, "Shows the match before this one in the list.");
        _toolTip.SetToolTip(_btnNext, "Shows the next match in the list.");
        _toolTip.SetToolTip(_chkUse, "The same as the tick in the list. Nothing changes until you click the last button there.");
        _toolTip.SetToolTip(_cboFile, "This video is in more than one place. Pick which file to play.");
        _toolTip.SetToolTip(_volume, "Volume.");
        _toolTip.SetToolTip(_seek, "Left and Right move 5 seconds. Click the script to jump to that moment.");
    }

    private TableLayoutPanel BuildHeader() {
        var header = new TableLayoutPanel {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            Padding = new Padding(LogicalToDeviceUnits(8))
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // The lengths one above the other, before the names, so they are easy to compare.
        void AddRow(string caption, Control length, Control name) {
            int row = header.RowCount++;
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            header.Controls.Add(new Label { Text = caption, AutoSize = true, ForeColor = Theme.MutedText, Anchor = AnchorStyles.Left | AnchorStyles.Top, Margin = new Padding(0, 2, 12, 2) }, 0, row);
            header.Controls.Add(length, 1, row);
            header.Controls.Add(name, 2, row);
        }

        header.RowCount = 0;
        AddRow("Video", _lblVideoLength, _lblVideoName);
        AddRow("Script", _lblScriptLength, _lblScriptName);

        int leftBehindRow = header.RowCount++;
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.Controls.Add(_lblLeftBehind, 2, leftBehindRow);
        _lblLeftBehind.ForeColor = Theme.MissingValue;

        int verdictRow = header.RowCount++;
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.Controls.Add(_lblVerdict, 1, verdictRow);
        header.SetColumnSpan(_lblVerdict, 2);

        AddRow("Names", _lblScore, _lblFactors);

        int fileRow = header.RowCount++;
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.Controls.Add(_cboFile, 1, fileRow);
        header.SetColumnSpan(_cboFile, 2);

        return header;
    }

    private TableLayoutPanel BuildTransport() {
        var bar = new TableLayoutPanel {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 5,
            BackColor = Theme.Toolbar,
            Padding = new Padding(6, 4, 6, 4),
            Margin = new Padding(0, 4, 0, 0)
        };
        for (int i = 0; i < 5; i++) bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 100);

        _volume.Width = LogicalToDeviceUnits(90);

        _btnPlay.Click += (_, _) => TogglePlay();
        _seek.MouseDown += (_, _) => _seeking = true;
        _seek.MouseUp += (_, _) => {
            _seeking = false;
            SeekTo((int)(_seek.Value / (double)SeekScale * _videoMs));
        };
        _volume.ValueChanged += (_, _) => _player.Volume = _volume.Value;

        bar.Controls.AddRange([_btnPlay, _lblTime, _seek,
            new Label { Text = "Volume", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(8, 2, 0, 2) }, _volume]);

        return bar;
    }

    /// <summary>Room for every axis, but never more than half the window.</summary>
    private void FitScriptRow() {
        int axes = Math.Max(1, _overview?.Tracks.Count ?? 1);
        int least = LogicalToDeviceUnits(90);
        int wanted = LogicalToDeviceUnits(16) + (axes * LogicalToDeviceUnits(46));

        _stage.RowStyles[1].Height = Math.Clamp(wanted, least, Math.Max(least, _stage.Height / 2));
    }

    protected override void OnShown(EventArgs e) {
        base.OnShown(e);
        ShowMatch(CurrentIndex);
        _uiTimer.Start();
    }

    // --- The match on show ---

    private void ShowMatch(int index) {
        if (index < 0 || index >= _candidates.Count) return;
        CurrentIndex = index;

        NameFixCandidate match = Current;

        _filling = true;
        _lblVideoName.Text = FileNames(match.VideoPaths);
        _lblScriptName.Text = FileNames(match.Renames.Select(rename => rename.From));
        // For an alternate no file is renamed, and what matters is what the video has already.
        IReadOnlyList<string> related = match.IsAlternate ? match.CurrentScripts : match.LeftBehind;
        _lblLeftBehind.Text = related.Count == 0 ? string.Empty
            : (match.IsAlternate ? "The video has now: " : "Not renamed with it: ") + string.Join(", ", related.Select(path => Path.GetFileName(path)));
        _lblLeftBehind.ForeColor = match.IsAlternate ? Theme.MutedText : Theme.MissingValue;
        _lblLeftBehind.Visible = related.Count > 0;
        _toolTip.SetToolTip(_lblLeftBehind, string.Join(Environment.NewLine, related));
        _lblScore.Text = $"{match.Score}%";
        _lblFactors.Text = string.Join(Environment.NewLine, ScriptNameFixer.Factors(match.VideoName, match.ScriptName));
        _toolTip.SetToolTip(_lblVideoName, string.Join(Environment.NewLine, match.VideoPaths));
        _toolTip.SetToolTip(_lblScriptName, string.Join(Environment.NewLine, match.Renames.Select(rename => rename.From)));

        _cboFile.Items.Clear();
        foreach (string path in match.VideoPaths) _cboFile.Items.Add(path);
        _cboFile.SelectedIndex = 0;
        _cboFile.Visible = match.VideoPaths.Count > 1;

        _chkUse.Text = match.Conflict ?? (match.IsAlternate ? "Add as an alternate script for this video" : match.IsCopy ? "Copy this script for the video" : "Rename this script to match");
        _chkUse.Enabled = match.Conflict is null;
        _chkUse.Checked = _isChecked(index);
        _filling = false;

        // A video can have several scripts suggested, one after the other in the list.
        List<NameFixCandidate> rivals = [.. _candidates.Where(other => string.Equals(other.VideoName, match.VideoName, StringComparison.OrdinalIgnoreCase))];
        _lblPosition.Text = $"{index + 1} of {_candidates.Count}"
                            + (rivals.Count > 1 ? $"  ·  script {rivals.IndexOf(match) + 1} of {rivals.Count} for this video" : string.Empty);
        _btnPrevious.Enabled = index > 0;
        _btnNext.Enabled = index < _candidates.Count - 1;

        LoadScript(match);
        PlayFile(0);

        // So Space plays and pauses rather than pressing the button last clicked.
        ActiveControl = null;
    }

    /// <summary>Each file's name on a line of its own; copies of one name in several folders are listed once.</summary>
    private static string FileNames(IEnumerable<string> paths) =>
        string.Join(Environment.NewLine, paths.Select(path => Path.GetFileName(path)).Distinct(StringComparer.OrdinalIgnoreCase));

    private async void LoadScript(NameFixCandidate match) {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();

        _overview = null;
        _scriptView.EmptyMessage = "Reading script...";
        ShowLengths();

        // The files the rename would take, the main one first.
        var scene = new SceneScripts(match.ScriptName, match.ScriptPath, [.. match.Renames.Skip(1).Select(rename => rename.From)]);

        try {
            ScriptOverview overview = await Task.Run(() => ScriptAnalysis.LoadAsync(scene, loading.Token), loading.Token);
            if (loading.IsCancellationRequested || IsDisposed) return;

            _overview = overview;
            if (overview.Tracks.Count == 0) _scriptView.EmptyMessage = "The script could not be read, or has no keyframes.";
        } catch (OperationCanceledException) {
            return;
        }

        FitScriptRow();
        ShowLengths();
    }

    private void ShowLengths() {
        ScriptOverview? script = _overview is { Tracks.Count: > 0 } ? _overview : null;

        _lblVideoLength.Text = _videoMs > 0 ? DurationMatch.Format(_videoMs) : _failed ? "?" : "...";
        _lblScriptLength.Text = script is not null ? DurationMatch.Format(script.DurationMs) : _overview is null ? "..." : "?";

        if (script is not null) {
            // The recorded length can cover an ending the script leaves still.
            int lastMs = script.Tracks.Max(track => track.Actions[^1].At);
            if (script.DurationMs - lastMs >= 1000) _lblScriptLength.Text += $"  (last move {DurationMatch.Format(lastMs)})";
        }

        if (_failed) {
            _lblVerdict.Text = "The video could not be played.";
            _lblVerdict.ForeColor = Theme.MissingValue;
        } else if (script is not null && _videoMs > 0) {
            DurationMatch match = DurationMatch.Of(_videoMs, script.DurationMs);
            _lblVerdict.Text = match.Description;
            _lblVerdict.ForeColor = match.Fit switch {
                DurationFit.Same => Theme.Success,
                DurationFit.EndsEarly => Theme.Text,
                _ => Theme.MissingValue
            };
        } else {
            _lblVerdict.Text = "Comparing the lengths...";
            _lblVerdict.ForeColor = Theme.MutedText;
        }

        // On the video's own timeline, so the playhead and the seek bar line up.
        _scriptView.Overview = script is not null && _videoMs > script.DurationMs ? script with { DurationMs = _videoMs } : script;
    }

    // --- Playback ---

    private void PlayFile(int startMs) {
        if (_cboFile.SelectedItem is not string path) return;

        _videoMs = 0;
        _failed = !File.Exists(path);

        if (_failed) {
            _player.Stop();
        } else {
            Media? previous = _media;
            _media = new Media(_libVlc, path, FromType.FromPath);
            if (startMs > 0) _media.AddOption(FormattableString.Invariant($":start-time={startMs / 1000.0:0.###}"));
            _player.Play(_media);
            previous?.Dispose();
        }

        ShowLengths();
    }

    private void TogglePlay() {
        if (_player.State is VLCState.Ended or VLCState.Stopped or VLCState.Error) PlayFile(0);
        else _player.SetPause(_player.IsPlaying);
    }

    private void SeekTo(int ms) {
        if (_videoMs <= 0) return;

        int target = Math.Clamp(ms, 0, Math.Max(0, _videoMs - 500));

        // A video that has played to its end has to be started again to move in it.
        if (_player.State is VLCState.Ended or VLCState.Stopped) PlayFile(target);
        else if (_player.IsSeekable) _player.Time = target;
    }

    private void UpdateTransport() {
        long length = _player.Length;

        // VLC finds the length after playback starts, and may correct it as it reads on.
        if ((!_failed && length > 0 && length != _videoMs) || (_failed && _lblVideoLength.Text == "...")) {
            if (length > 0) _videoMs = (int)Math.Min(int.MaxValue, length);
            ShowLengths();
        }

        long time = _player.State == VLCState.Ended ? _videoMs : Math.Max(0, _player.Time);

        _btnPlay.Text = _player.IsPlaying ? "Pause" : "Play";
        _lblTime.Text = $"{DurationMatch.Format(time)} / {DurationMatch.Format(_videoMs)}";
        if (!_seeking && _videoMs > 0) _seek.Value = (int)Math.Clamp(time * SeekScale / _videoMs, 0, SeekScale);
        _scriptView.PlayheadMs = _videoMs > 0 ? time : null;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if (ActiveControl is ComboBox) return base.ProcessCmdKey(ref msg, keyData);

        switch (keyData) {
            case Keys.Space when ActiveControl is not ButtonBase:
                TogglePlay();
                return true;
            case Keys.Left or Keys.Right:
                SeekTo((int)_player.Time + (keyData == Keys.Left ? -KeySeekMs : KeySeekMs));
                return true;
            default:
                return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        base.OnFormClosing(e);
        if (e.Cancel) return;

        _uiTimer.Stop();
        _loading?.Cancel();
    }

    protected override void Dispose(bool disposing) {
        // Once only: a second Stop on the freed VLC player would take the app down.
        if (disposing && !_disposed) {
            _disposed = true;
            _uiTimer.Dispose();
            _toolTip.Dispose();
            _loading?.Cancel();

            // Stopped while the view VLC draws into still exists.
            _player.Stop();
            _video.MediaPlayer = null;
            _player.Dispose();
            _media?.Dispose();
            _libVlc.Dispose();
        }

        base.Dispose(disposing);
    }
}
