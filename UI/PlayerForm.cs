using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

using LibVLCSharp.Shared;
using LibVLCSharp.WinForms;

using LogLevel = AttcksMergeTool.Services.LogLevel;

namespace AttcksMergeTool.UI;

/// <summary>
/// Plays videos from any number of folders with their funscripts - found in any number of
/// other folders - shown under the picture and, when a device is connected, sent to it as
/// TCode in time with the video.
/// </summary>
/// <remarks>
/// Split by concern: this file is the window, playback and the device; the library list,
/// its filters and the flags are in <c>PlayerForm.Library.cs</c>, picking between a video's
/// scripts in <c>PlayerForm.Scripts.cs</c>, and the hotkeys in
/// <c>PlayerForm.Keys.cs</c>.
/// </remarks>
public sealed partial class PlayerForm : Form
{
    private const int SeekScale = 10_000;

    private readonly Func<AppSettings> _settings;
    private readonly Action _saveSettings;

    private readonly LibVLC _libVlc;
    private readonly LibVLCSharp.Shared.MediaPlayer _player;
    private readonly VideoView _video = new() { Dock = DockStyle.Fill, BackColor = Color.Black };

    // --- Toolbar ---

    private readonly Button _btnSettings = NewButton("Settings...");
    private readonly Button _btnRescan = NewButton("Rescan");
    private readonly Button _btnConnect = NewButton("Connect Device");
    private readonly Button _btnHome = NewButton("Home");
    private readonly Button _btnKeys = NewButton("Keys");
    private readonly CheckBox _chkShowScript = new() { Text = "Show script", AutoSize = true, Margin = new Padding(15, 7, 5, 0) };

    private readonly Label _lblDevice = new() {
        AutoSize = true,
        ForeColor = Theme.MutedText,
        Margin = new Padding(10, 8, 5, 0)
    };

    /// <summary>The last hotkey's effect, for when there is no picture to show it on.</summary>
    private readonly Label _lblMessage = new() {
        AutoSize = true,
        ForeColor = Theme.Link,
        Margin = new Padding(15, 8, 5, 0)
    };

    // --- Transport ---

    private readonly Button _btnPrevious = NewButton("Prev");
    private readonly Button _btnPlay = NewButton("Play");
    private readonly Button _btnStop = NewButton("Stop");
    private readonly Button _btnNext = NewButton("Next");
    private readonly CheckBox _chkShuffle = new() { Text = "Shuffle", AutoSize = true, TabStop = false, Margin = new Padding(8, 7, 3, 0) };
    private readonly Button _btnFullscreen = NewButton("Fullscreen");

    private readonly ThemeSlider _seek = new() { Maximum = SeekScale, Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = "Position" };

    private readonly ThemeSlider _volume = new() { Maximum = 100, Anchor = AnchorStyles.Left, AccessibleName = "Volume" };
    private readonly Label _lblTime = new() { AutoSize = true, Margin = new Padding(8, 8, 8, 0), Font = Theme.LogFont };

    private readonly ScriptWaveformView _scriptView = new() { Dock = DockStyle.Fill };

    private readonly SplitContainer _split = new() {
        Dock = DockStyle.Fill,
        FixedPanel = FixedPanel.Panel1,
        SplitterWidth = 6
    };

    private readonly TableLayoutPanel _stage = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
    private readonly BarPanel _toolbar = new(DockStyle.Top) { WrapContents = false };
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 50 };

    private readonly Action<MergeProject> _openMergeProject;
    private PlayerItem? _current;
    private ScriptOverview? _overview;
    private Media? _media;

    private ITCodeLink? _link;
    private DeviceSyncRunner? _runner;

    private bool _disposed;
    private bool _seeking;
    private bool _fullscreen;
    private FormWindowState _windowedState;
    private Rectangle _windowedBounds;

    /// <param name="settings">The live settings. Read through a function because the options dialog replaces them.</param>
    /// <param name="saveSettings">Writes the settings to disk.</param>
    /// <param name="openMergeProject">Opens a playlist in the main window, to be merged.</param>
    public PlayerForm(Func<AppSettings> settings, Action saveSettings, Action<MergeProject> openMergeProject) {
        _settings = settings;
        _openMergeProject = openMergeProject;
        _saveSettings = saveSettings;

        Core.Initialize();
        _libVlc = new LibVLC("--no-video-title-show");
        _player = new LibVLCSharp.Shared.MediaPlayer(_libVlc) {
            EnableHardwareDecoding = true,
            EnableKeyInput = false,
            EnableMouseInput = false
        };

        _video.MediaPlayer = _player;

        // VLC raises these on its own threads, and calling back into it from one deadlocks.
        _player.EndReached += (_, _) => OnUi(() => PlayRelative(1));
        _player.EncounteredError += (_, _) => OnUi(() => SetStatus($"Could not play {_current?.Name}.", LogLevel.Error));
        _player.LengthChanged += (_, _) => OnUi(FitScriptToVideo);

        _detailsCache = PlayerDetailsCache.Load(MergeOptions.ResolvePath(PlayerDetailsCache.DefaultFileName));

        BuildUi();
    }

    private PlayerSettings Settings => _settings().Player;

    /// <summary>Runs <paramref name="action"/> on the UI thread, unless the window has gone.</summary>
    private void OnUi(Action action) {
        if (IsDisposed || !IsHandleCreated) return;

        try {
            BeginInvoke(() => {
                if (!IsDisposed) action();
            });
        } catch (InvalidOperationException) {
            // The handle went between the check and the call.
        }
    }

    // --- Layout ---

    private void BuildUi() {
        Text = "Player";
        Size = new Size(1600, 1000);
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        KeyPreview = true;

        _btnPlay.BackColor = Theme.PrimaryAction;

        _scriptView.TimeClicked += SeekTo;
        _scriptView.EmptyMessage = "No funscript for this video.";
        _scriptView.TabStop = false;

        _stage.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _stage.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _stage.RowStyles.Add(new RowStyle(SizeType.Absolute, 260));
        _stage.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _stage.Controls.Add(_video, 0, 0);
        _stage.Controls.Add(_scriptView, 0, 1);
        _stage.Controls.Add(BuildTransport(), 0, 2);
        _video.Margin = new Padding(0);
        _scriptView.Margin = new Padding(0, 4, 0, 0);

        _split.BackColor = Theme.Toolbar;
        _split.Panel1.Controls.Add(BuildLibraryPanel());
        _split.Panel2.Controls.Add(_stage);

        _toolbar.Controls.AddRange([_btnConnect, _btnHome, _lblDevice]);
        _toolbar.AddSeparator();
        _toolbar.Controls.AddRange([_btnRescan, _chkShowScript, _btnScript]);
        _toolbar.AddSeparator();
        _toolbar.Controls.AddRange([_btnKeys, _btnSettings, _lblMessage]);

        foreach (Control control in _toolbar.Controls) control.TabStop = false;

        BuildScriptPicker();
        _btnSettings.Click += (_, _) => OpenSettings();
        _btnRescan.Click += async (_, _) => await ScanAsync(full: true);
        _btnConnect.Click += (_, _) => ToggleDevice();
        _btnHome.Click += (_, _) => HomeDevice();
        _btnKeys.Click += (_, _) => ShowKeys();
        _btnHome.Enabled = false;

        _chkShowScript.CheckedChanged += (_, _) => {
            Settings.ShowScript = _chkShowScript.Checked;
            ApplyScriptVisibility();
        };

        _uiTimer.Tick += (_, _) => {
            UpdateTransport();
            RefreshListIfDetailsChanged();
        };

        Controls.Add(_split);
        Controls.Add(_toolbar);

        SetDeviceStatus("Device not connected.", Theme.MutedText);
    }

    private TableLayoutPanel BuildTransport() {
        var bar = new TableLayoutPanel {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 10,
            BackColor = Theme.Toolbar,
            Padding = new Padding(6, 4, 6, 4),
            Margin = new Padding(0, 4, 0, 0)
        };

        for (int i = 0; i < 10; i++) bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles[6] = new ColumnStyle(SizeType.Percent, 100);

        _volume.Width = LogicalToDeviceUnits(90);

        _btnPrevious.Click += (_, _) => PlayRelative(-1);
        _btnPlay.Click += (_, _) => TogglePlay();
        _btnStop.Click += (_, _) => StopPlayback();
        _btnNext.Click += (_, _) => PlayRelative(1);
        _btnFullscreen.Click += (_, _) => ToggleFullscreen();

        _chkShuffle.CheckedChanged += (_, _) => {
            Settings.Shuffle = _chkShuffle.Checked;
            _shuffle.Reset(_current?.VideoPath);
            _saveSettings();
        };
        _toolTip.SetToolTip(_chkShuffle, "Play the videos in the list in a random order, each one once. (R)");

        foreach (Button button in new[] { _btnPrevious, _btnPlay, _btnStop, _btnNext, _btnFullscreen }) button.TabStop = false;

        _seek.MouseDown += (_, _) => _seeking = true;
        _seek.MouseUp += (_, _) => {
            _seeking = false;
            if (_player.Length > 0) SeekTo((int)(_seek.Value / (double)SeekScale * _player.Length));
        };

        _volume.ValueChanged += (_, _) => {
            _player.Volume = _volume.Value;
            Settings.Volume = _volume.Value;
        };

        bar.Controls.AddRange([_btnPrevious, _btnPlay, _btnStop, _btnNext, _chkShuffle, _lblTime, _seek,
            new Label { Text = "Volume", AutoSize = true, Margin = new Padding(8, 0, 0, 0) }, _volume, _btnFullscreen]);

        // Every control in the middle of the strip, whatever its height.
        foreach (Control control in bar.Controls) {
            control.Margin = new Padding(control.Margin.Left, 2, control.Margin.Right, 2);
            if (control != _seek) control.Anchor = AnchorStyles.Left;
        }

        return bar;
    }

    private static Button NewButton(string caption) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        Margin = new Padding(3, 2, 3, 2)
    };

    protected override async void OnShown(EventArgs e) {
        base.OnShown(e);

        _split.Panel1MinSize = 260;
        _split.SplitterDistance = LogicalToDeviceUnits(330);

        _chkShowScript.Checked = Settings.ShowScript;
        _volume.Value = Settings.Volume;
        _chkShuffle.Checked = Settings.Shuffle;
        LoadFilterControls();
        LoadPlaylists();
        ApplyScriptVisibility();
        _uiTimer.Start();

        if (Settings.VideoFolders.Count == 0) {
            _lblLibrary.Text = "Add your video folders in Settings.";
            OpenSettings();
        } else {
            await OpenLibraryAsync();
        }
    }

    /// <summary>
    /// Room for every axis of the script on show at a readable size, scaled for the display,
    /// but never more than half the picture's share of the window.
    /// </summary>
    private float ScriptPanelHeight() {
        int axes = Math.Max(1, _overview?.Tracks.Count ?? 1);
        int wanted = LogicalToDeviceUnits(16) + (axes * LogicalToDeviceUnits(46));

        return Math.Clamp(wanted, LogicalToDeviceUnits(90), Math.Max(LogicalToDeviceUnits(90), _stage.Height / 2));
    }

    private void ApplyScriptVisibility() {
        bool show = _chkShowScript.Checked && !_fullscreen;
        _scriptView.Visible = show;
        _stage.RowStyles[1].Height = show ? ScriptPanelHeight() : 0;
    }

    private void OpenSettings() {
        using var dialog = new PlayerSettingsForm(Settings, _settings().VideoExtensions, () => _runner?.Sync);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        bool foldersChanged = !Settings.VideoFolders.SequenceEqual(dialog.Result.VideoFolders)
                              || !Settings.ScriptFolders.SequenceEqual(dialog.Result.ScriptFolders)
                              || Settings.IncludeSubfolders != dialog.Result.IncludeSubfolders;

        _settings().Player = dialog.Result;
        _saveSettings();

        // A running device picks up ranges, offset and rate straight away.
        if (_runner is { } runner) ApplyDeviceSettings(runner.Sync);

        if (foldersChanged) _ = ScanAsync(full: false);
    }

    // --- Playback ---

    private void Play(PlayerItem item) {
        if (!File.Exists(item.VideoPath)) {
            SetStatus($"{item.Name} is no longer at {item.VideoPath}. Rescan to refresh the list.", LogLevel.Warning);
            return;
        }

        _current = item;
        _shuffle.Record(item.VideoPath);
        UpdateScriptButton();

        Text = $"Player - {item.Name}";
        FillList();

        Media? previous = _media;
        _media = new Media(_libVlc, item.VideoPath, FromType.FromPath);
        _player.Play(_media);
        _player.SetRate(1F);
        previous?.Dispose();

        // The keys belong to the player once something is playing, not to the list.
        ActiveControl = null;

        ShowScriptOf(item);
        ReadAuthors(item);
    }

    private void ShowScriptOf(PlayerItem item) {
        _overview = null;
        _scriptView.Overview = null;
        _scriptView.EmptyMessage = item.Scene is null ? "No funscript for this video." : "Reading script...";
        if (_runner is { } runner) runner.Sync.Script = null;

        if (item.Scene is { } scene) LoadScript(item, scene);
    }

    /// <summary>Reads the script of the video just started, and shows it and gives it to the device.</summary>
    private async void LoadScript(PlayerItem item, SceneScripts scene) {
        ScriptOverview overview = await Task.Run(() => ScriptAnalysis.LoadAsync(scene));

        // Closed meanwhile: VLC's player is freed, and touching it would take the app down.
        if (IsDisposed) return;

        // By path: a library scan finishing meanwhile swaps in a new item for the same video.
        if (_current is not { } current || !SamePath(current, item)) return;

        // Another script was picked meanwhile, and may have been read first.
        if (!string.Equals(current.ScriptKey, ScriptVersion.KeyOf(scene), StringComparison.OrdinalIgnoreCase)) return;

        _overview = overview;
        if (_runner is { } active) active.Sync.Script = overview;
        FitScriptToVideo();

        if (overview.Tracks.Count == 0) _scriptView.EmptyMessage = "The script has no keyframes.";
    }

    /// <summary>
    /// Shows the script on the video's own timeline, once VLC knows how long the video is,
    /// so the playhead and a click on the rows line up with the seek bar.
    /// </summary>
    private void FitScriptToVideo() {
        if (_overview is not { } overview) return;

        long length = _player.Length;
        _scriptView.Overview = length > overview.DurationMs ? overview with { DurationMs = (int)length } : overview;
        ApplyScriptVisibility();
    }

    private void TogglePlay() {
        if (_player.Media is null) {
            if (Settings.Shuffle && _lstVideos.SelectedItems.Count == 0) {
                PlayRelative(1);
                return;
            }

            if (_lstVideos.SelectedItems.Count == 0 && _lstVideos.Items.Count > 0) _lstVideos.Items[0].Selected = true;
            PlaySelected();
            return;
        }

        if (_player.IsPlaying) {
            _player.SetPause(true);
        } else if (_player.State is VLCState.Ended or VLCState.Stopped) {
            _player.Play(_player.Media);
        } else {
            _player.SetPause(false);
        }
    }

    private void StopPlayback() {
        _player.Stop();
        HomeDevice();
    }

    private void SeekTo(int ms) {
        if (_player.Media is null || !_player.IsSeekable) return;
        _player.Time = Math.Clamp(ms, 0, Math.Max(0, _player.Length - 500));
    }

    private void SeekBy(int ms) {
        SeekTo((int)_player.Time + ms);
        ShowMessage($"{(ms < 0 ? "-" : "+")}{Math.Abs(ms) / 1000}s  {Format(Math.Max(0, _player.Time + ms))}");
    }

    private void UpdateTransport() {
        long time = Math.Max(0, _player.Time);
        long length = Math.Max(0, _player.Length);

        _btnPlay.Text = _player.IsPlaying ? "Pause" : "Play";

        float rate = _player.Rate;
        _lblTime.Text = $"{Format(time)} / {Format(length)}" + (Math.Abs(rate - 1F) > 0.01F ? $"  {rate:0.##}x" : string.Empty);

        if (!_seeking && length > 0) _seek.Value = (int)Math.Clamp(time * SeekScale / length, 0, SeekScale);

        _scriptView.PlayheadMs = _player.Media is null ? null : time;
    }

    private static string Format(long ms) {
        var span = TimeSpan.FromMilliseconds(ms);
        return span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss") : span.ToString(@"m\:ss");
    }

    // --- Device ---

    private void ToggleDevice() {
        if (_runner is not null) {
            Disconnect("Device disconnected.", Theme.MutedText);
            return;
        }

        PlayerSettings settings = Settings;

        if (settings.SerialPort.Length == 0) {
            SetDeviceStatus("Choose the device's COM port in Settings first.", Theme.ForLogLevel(LogLevel.Warning));
            return;
        }

        try {
            _link = new SerialTCodeLink(settings.SerialPort, settings.BaudRate, settings.DtrRts);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) {
            SetDeviceStatus($"Could not open {settings.SerialPort}: {ex.Message}", Theme.ForLogLevel(LogLevel.Error));
            return;
        }

        var sync = new DeviceSync { Script = _overview };
        ApplyDeviceSettings(sync);

        var started = new DeviceSyncRunner(_link, sync, ReadPlayer);
        _runner = started;
        started.Faulted += ex => OnUi(() => {
            // Not if the device has been connected afresh since.
            if (_runner == started) Disconnect($"Device lost: {ex.Message}", Theme.ForLogLevel(LogLevel.Error));
        });

        _btnConnect.Text = "Disconnect";
        _btnConnect.BackColor = Theme.ConfirmAction;
        _btnHome.Enabled = true;
        SetDeviceStatus($"Connected on {_link.Description}.", Theme.ForLogLevel(LogLevel.Success));

        HomeDevice();
    }

    /// <summary>Read on the sync thread; VLC allows these to be read from any thread.</summary>
    private (long TimeMs, bool Playing, double Rate) ReadPlayer() =>
        (_player.Time, _player.IsPlaying, _player.Rate);

    private void ApplyDeviceSettings(DeviceSync sync) {
        PlayerSettings settings = Settings;
        sync.Ranges = [.. settings.Axes.Select(axis => axis.Clone())];
        sync.OffsetMs = settings.OffsetMs;
        sync.UpdateRateHz = settings.UpdateRateHz;
        sync.Curve = settings.Curve;
        sync.AutoHome = settings.AutoHome;
        sync.AutoHomeDelayMs = settings.AutoHomeDelayMs;
        sync.AutoHomeDurationMs = settings.AutoHomeDurationMs;
        sync.AutoHomeDuringHolds = settings.AutoHomeDuringHolds;
        sync.MotionWithoutScript = settings.MotionWithoutScript;

        LoadLoopScripts(sync, settings);
    }

    /// <summary>
    /// Reads the funscripts that axes loop as motion, and the learned patterns, in the background;
    /// until they are read, or if one cannot be, that axis simply has no motion.
    /// </summary>
    private async void LoadLoopScripts(DeviceSync sync, PlayerSettings settings) {
        string[] paths = [.. settings.Axes
            .Where(axis => axis.Motion.Kind == MotionKind.Script && axis.Motion.ScriptPath.Length > 0)
            .Select(axis => axis.Motion.ScriptPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

        var loaded = new Dictionary<string, IReadOnlyList<ActionPoint>>(StringComparer.OrdinalIgnoreCase);
        var unreadable = new List<string>();

        foreach (string path in paths) {
            try {
                Funscript script = await Task.Run(() => ScriptReader.ReadAsync(path));
                List<ActionPoint> actions = [.. (script.Actions ?? []).OrderBy(action => action.At)];

                if (actions.Count >= 2) loaded[path] = actions;
                else unreadable.Add(Path.GetFileName(path));
            } catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
                unreadable.Add(Path.GetFileName(path));
            }
        }

        sync.LoopScripts = loaded;

        if (settings.Axes.Any(axis => axis.Enabled && axis.Motion.Kind == MotionKind.Learned)) {
            string path = MergeOptions.ResolvePath(MotionPatternLibrary.DefaultFileName);
            sync.Patterns = await Task.Run(() => MotionPatternLibrary.Load(path));

            if (sync.Patterns is null) {
                SetDeviceStatus("No motion patterns learned yet: use Learn from My Scripts in an axis's Motion settings.", Theme.ForLogLevel(LogLevel.Warning));
            }
        }

        if (unreadable.Count > 0) {
            SetDeviceStatus($"Motion script not usable (missing, unreadable or under two keyframes): {string.Join(", ", unreadable)}",
                Theme.ForLogLevel(LogLevel.Warning));
        }
    }

    /// <summary>Sends every axis to its rest position, slowly. While the script plays, it eases straight back in.</summary>
    private void HomeDevice() {
        if (_runner is not { } runner) return;

        try {
            runner.SendNow(runner.Sync.HomeLine());
        } catch (Exception ex) when (DeviceSyncRunner.IsLinkFailure(ex)) {
            Disconnect($"Device lost: {ex.Message}", Theme.ForLogLevel(LogLevel.Error));
        }
    }

    /// <summary>Stops the sync thread, homes the device and closes its port. Touches no controls.</summary>
    private void ReleaseDevice() {
        DeviceSyncRunner? runner = _runner;
        ITCodeLink? link = _link;
        _runner = null;
        _link = null;

        if (runner is not null) {
            // Stopped first, or its next step would override the move home.
            runner.Dispose();

            try {
                runner.SendNow(runner.Sync.HomeLine());
            } catch (Exception ex) when (DeviceSyncRunner.IsLinkFailure(ex)) {
                // Going away anyway.
            }
        }

        link?.Dispose();
    }

    private void Disconnect(string message, Color colour) {
        ReleaseDevice();

        _btnConnect.Text = "Connect Device";
        _btnConnect.BackColor = Theme.SecondaryAction;
        _btnHome.Enabled = false;
        SetDeviceStatus(message, colour);
    }

    private void SetDeviceStatus(string message, Color colour) {
        _lblDevice.Text = message;
        _lblDevice.ForeColor = colour;
    }

    private void SetStatus(string message, LogLevel level) {
        _lblLibrary.Text = message;
        _lblLibrary.ForeColor = Theme.ForLogLevel(level);
    }

    // --- Fullscreen and closing ---

    /// <summary>The picture and the transport only, filling the screen.</summary>
    private void ToggleFullscreen() {
        _fullscreen = !_fullscreen;

        if (_fullscreen) {
            _windowedState = WindowState;
            _windowedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
        } else {
            // Through a normal window at its old size: changing the border while maximized makes
            // the full screen the size to go back to.
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = _windowedBounds;
            WindowState = _windowedState;
        }

        _toolbar.Visible = !_fullscreen;
        _split.Panel1Collapsed = _fullscreen;
        _btnFullscreen.Text = _fullscreen ? "Exit Fullscreen" : "Fullscreen";
        ApplyScriptVisibility();
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        _uiTimer.Stop();
        _closing.Cancel();
        CancelDetailScan();
        Disconnect("Device disconnected.", Theme.MutedText);
        SaveFilter();
        _saveSettings();
        _detailsCache.Save(_items);

        base.OnFormClosing(e);
    }

    /// <remarks>
    /// Runs once only. A form shown without a dialog is disposed by Windows Forms as it closes,
    /// and anyone holding it may dispose it as well; a second <c>Stop</c> on the freed VLC
    /// player is an access violation that takes the whole app down.
    /// </remarks>
    protected override void Dispose(bool disposing) {
        if (disposing && !_disposed) {
            _disposed = true;

            // Normally done as the window closes, but a form can be disposed without closing, and
            // the sync thread must not read the VLC player once it is freed.
            ReleaseDevice();

            _uiTimer.Dispose();
            _detailScan?.Dispose();
            _closing.Dispose();

            // Stop before disposing: VLC tears down the output window on Stop, and the view must
            // still exist for it.
            _player.Stop();
            _video.MediaPlayer = null;
            _player.Dispose();
            _media?.Dispose();
            _libVlc.Dispose();
        }

        base.Dispose(disposing);
    }
}
