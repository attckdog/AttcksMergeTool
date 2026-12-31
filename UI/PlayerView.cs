using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

using LibVLCSharp.Shared;
using LibVLCSharp.WinForms;

using LogLevel = AttcksMergeTool.Services.LogLevel;

namespace AttcksMergeTool.UI;

/// <summary>
/// Plays videos with their funscripts shown under the picture and, when a device is connected,
/// sent to it as TCode in time with the video.
/// </summary>
/// <remarks>
/// It plays on, and goes on driving the device, while another view is on show. Split by concern:
/// this file is playback and the device, what plays next is in <c>PlayerView.Queue.cs</c>, chapters
/// in <c>PlayerView.Chapters.cs</c> and the hotkeys in <c>PlayerView.Keys.cs</c>.
/// </remarks>
public sealed partial class PlayerView : UserControl
{
    private const int SeekScale = 10_000;

    private readonly VideoLibrary _library;
    private readonly Action _saveSettings;
    private readonly ScriptPicker _scripts;

    private readonly LibVLC _libVlc;
    private readonly LibVLCSharp.Shared.MediaPlayer _player;
    private readonly VideoView _video = new() { Dock = DockStyle.Fill, BackColor = Color.Black };

    // --- Toolbar ---

    private readonly Button _btnSettings = NewButton("Settings...");
    private readonly Button _btnScript = NewButton("Script \u25BE");
    private readonly ContextMenuStrip _scriptMenu = new();
    private readonly Button _btnConnect = NewButton("Connect Device");
    private readonly Button _btnHome = NewButton("Home");
    private readonly Button _btnKeys = NewButton("Keys");
    private readonly CheckBox _chkShowQueue = new() { Text = "Up next", AutoSize = true, Margin = new Padding(5, 7, 5, 0) };
    private readonly CheckBox _chkShowScript = new() { Text = "Show script", AutoSize = true, Margin = new Padding(5, 7, 5, 0) };
    private readonly Tips _toolTip = new();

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

    private PlayerItem? _current;
    private ScriptOverview? _overview;
    private Media? _media;

    private ITCodeLink? _link;
    private DeviceSyncRunner? _runner;

    private bool _disposed;
    private bool _seeking;
    private bool _fullscreen;

    /// <summary>Set while the controls are being given the saved settings, so that is not taken as the user changing them.</summary>
    private bool _loadingSettings;

    /// <param name="saveSettings">Writes the settings to disk.</param>
    public PlayerView(VideoLibrary library, Action saveSettings) {
        _library = library;
        _saveSettings = saveSettings;
        _scripts = new ScriptPicker(library, this, ShowMessage);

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

        BuildUi();

        _library.Changed += LibraryChanged;
        _library.DetailsChanged += FillQueue;
    }

    private PlayerSettings Settings => _library.Settings;

    /// <summary>The video playing or last played, or null.</summary>
    public PlayerItem? Current => _current;

    public bool IsPlaying => _player.IsPlaying;

    /// <summary>Whether there is a video to pause, stop or carry on with.</summary>
    public bool HasVideo => _current is not null && _player.Media is not null && _player.State is not (VLCState.Stopped or VLCState.Ended or VLCState.NothingSpecial);

    /// <summary>Where the video has got to and how long it is, as shown.</summary>
    public string TimeText => _lblTime.Text;

    /// <summary>The device's sync while one is connected, for trying settings out on it.</summary>
    public DeviceSync? Device => _runner?.Sync;

    /// <summary>Raised to give the player the whole screen, or to take it back.</summary>
    public event Action<bool>? FullscreenChanged;

    /// <summary>Raised by the search key, whose field is in the library.</summary>
    public event Action? SearchRequested;

    /// <summary>Raised by the Settings button.</summary>
    public event Action? SettingsRequested;

    /// <summary>Runs <paramref name="action"/> on the UI thread, unless the view has gone.</summary>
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
        // Room for the splitter's minimums until the view is given its real size.
        Size = new Size(1600, 1000);
        Dock = DockStyle.Fill;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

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
        _split.Panel1.Controls.Add(BuildQueuePanel());
        _split.Panel2.Controls.Add(_stage);

        _toolbar.Controls.AddRange([_btnConnect, _btnHome, _lblDevice]);
        _toolbar.AddSeparator();
        _toolbar.Controls.AddRange([_chkShowQueue, _chkShowScript, _btnScript]);
        _toolbar.AddSeparator();
        _toolbar.Controls.AddRange([_btnKeys, _btnSettings, _lblMessage]);

        foreach (Control control in _toolbar.Controls) control.TabStop = false;

        Theme.StyleMenu(_scriptMenu);
        _btnScript.Enabled = false;
        _btnScript.Click += (_, _) => {
            if (_current is not { } item) return;

            _scripts.FillMenu(_scriptMenu.Items, item);
            _scriptMenu.Show(_btnScript, new Point(0, _btnScript.Height));
        };
        _btnSettings.Click += (_, _) => SettingsRequested?.Invoke();
        _btnConnect.Click += (_, _) => ToggleDevice();
        _btnHome.Click += (_, _) => HomeDevice();
        _btnKeys.Click += (_, _) => ShowKeys(this);
        _btnHome.Enabled = false;

        _chkShowScript.CheckedChanged += (_, _) => {
            if (!_loadingSettings) Settings.ShowScript = _chkShowScript.Checked;
            ApplyScriptVisibility();
        };

        _chkShowQueue.CheckedChanged += (_, _) => {
            if (!_loadingSettings) Settings.ShowQueue = _chkShowQueue.Checked;
            _split.Panel1Collapsed = _fullscreen || !_chkShowQueue.Checked;
        };
        _toolTip.SetToolTip(_btnScript, "Picks between a video's scripts, or adds another. Play a video first.");
        _toolTip.SetToolTip(_btnConnect, "Connects to the COM port chosen in Settings, or disconnects from it. (Ctrl+D)");
        _toolTip.SetToolTip(_btnHome, "Moves every axis to its rest position. (H)");
        _toolTip.SetToolTip(_chkShowScript, "Shows each axis of the script under the picture. Click it to jump to that moment. (C)");
        _toolTip.SetToolTip(_btnKeys, "Lists every key that works in the player. (F1)");
        _toolTip.SetToolTip(_btnSettings, "Opens the device settings: COM port, offset, limits and motion.");
        _toolTip.SetToolTip(_chkShowQueue, "The videos that play after this one.");

        _uiTimer.Tick += (_, _) => UpdateTransport();

        Controls.Add(_split);
        Controls.Add(_toolbar);

        SetDeviceStatus("Device not connected.", Theme.MutedText);
    }

    /// <summary>The seek bar along the top, at full width so that chapters can be told apart, and the buttons beneath.</summary>
    private TableLayoutPanel BuildTransport() {
        var bar = new TableLayoutPanel {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 11,
            RowCount = 2,
            BackColor = Theme.Toolbar,
            Padding = new Padding(6, 4, 6, 4),
            Margin = new Padding(0, 4, 0, 0)
        };

        for (int i = 0; i < 11; i++) bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles[6] = new ColumnStyle(SizeType.Percent, 100);

        _volume.Width = LogicalToDeviceUnits(90);

        _btnPrevious.Click += (_, _) => PlayRelative(-1);
        _btnPlay.Click += (_, _) => TogglePlay();
        _btnStop.Click += (_, _) => StopPlayback();
        _btnNext.Click += (_, _) => PlayRelative(1);
        _btnFullscreen.Click += (_, _) => ToggleFullscreen();

        _chkShuffle.CheckedChanged += (_, _) => {
            if (_loadingSettings) return;

            Settings.Shuffle = _chkShuffle.Checked;
            _queue.RestartShuffle();
            _saveSettings();
        };
        _toolTip.SetToolTip(_btnPrevious, "Plays the previous video. (P)");
        _toolTip.SetToolTip(_btnPlay, "Play or pause. The device holds still while paused. (Space)");
        _toolTip.SetToolTip(_btnStop, "Stops the video and homes the device. (S)");
        _toolTip.SetToolTip(_btnNext, "Plays the next video. (N)");
        _toolTip.SetToolTip(_volume, "Volume. (Up and Down; M mutes)");
        _toolTip.SetToolTip(_btnFullscreen, "Fills the screen with the video. (F, and Escape to leave)");
        _toolTip.SetToolTip(_chkShuffle, "Play the videos up next in a random order, each one once. (R)");

        foreach (Button button in new[] { _btnPrevious, _btnPlay, _btnStop, _btnNext, _btnFullscreen }) button.TabStop = false;

        WireChapters();
        _seek.MouseDown += (_, _) => _seeking = true;
        _seek.MouseUp += (_, _) => {
            _seeking = false;
            if (_player.Length > 0) SeekTo((int)(_seek.Value / (double)SeekScale * _player.Length));
        };

        _volume.ValueChanged += (_, _) => {
            _player.Volume = _volume.Value;
            if (!_loadingSettings) Settings.Volume = _volume.Value;
        };

        bar.Controls.AddRange([_btnPrevious, _btnPlay, _btnStop, _btnNext, _chkShuffle, _lblTime]);
        bar.Controls.Add(_btnChapters, 7, 1);
        bar.Controls.Add(new Label { Text = "Volume", AutoSize = true, Margin = new Padding(8, 0, 0, 0) }, 8, 1);
        bar.Controls.Add(_volume, 9, 1);
        bar.Controls.Add(_btnFullscreen, 10, 1);
        for (int column = 0; column <= 5; column++) bar.SetCellPosition(bar.Controls[column], new TableLayoutPanelCellPosition(column, 1));

        bar.Controls.Add(_seek, 0, 0);
        bar.SetColumnSpan(_seek, bar.ColumnCount);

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

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);

        // Once the view has the size the window gives it.
        BeginInvoke(() => {
            _split.Panel1MinSize = LogicalToDeviceUnits(180);
            _split.SplitterDistance = Math.Min(LogicalToDeviceUnits(300), _split.Width / 3);
            ApplyScriptVisibility();
        });

        LoadSettings();
        _uiTimer.Start();
    }

    /// <summary>Gives the controls the saved settings.</summary>
    private void LoadSettings() {
        _loadingSettings = true;

        try {
            _chkShowScript.Checked = Settings.ShowScript;
            _chkShowQueue.Checked = Settings.ShowQueue;
            _split.Panel1Collapsed = _fullscreen || !Settings.ShowQueue;
            _volume.Value = Settings.Volume;
            _chkShuffle.Checked = Settings.Shuffle;
        } finally {
            _loadingSettings = false;
        }
    }

    /// <summary>Takes up changed settings: a running device gets ranges, offset and rate straight away.</summary>
    public void SettingsReplaced() {
        LoadSettings();
        if (_runner is { } runner) ApplyDeviceSettings(runner.Sync);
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

    // --- Playback ---

    private void Play(PlayerItem item) {
        if (!File.Exists(item.VideoPath)) {
            SetStatus($"{item.Name} is no longer at {item.VideoPath}. Rescan the library to refresh it.", LogLevel.Warning);
            return;
        }

        _current = item;
        _queue.Started(item.VideoPath);
        UpdateScriptButton();
        FillQueue();
        ShowCurrentInQueue();

        Media? previous = _media;
        _media = new Media(_libVlc, item.VideoPath, FromType.FromPath);
        _player.Play(_media);
        _player.SetRate(1F);
        previous?.Dispose();

        // The keys belong to the player once something is playing, not to the list.
        ReleaseFocus();

        ShowScriptOf(item);
        ReadVideoChapters(item);
        ReadAuthors(item);
    }

    /// <summary>Takes the focus off the queue or a field, so that the hotkeys have the keys.</summary>
    private void ReleaseFocus() {
        if (ContainsFocus && FindForm() is { } window) window.ActiveControl = null;
    }

    private async void ReadAuthors(PlayerItem item) {
        await _scripts.ReadAuthorsAsync(item);
        if (!IsDisposed) UpdateScriptButton();
    }

    private void UpdateScriptButton() {
        PlayerItem? item = _current;
        bool several = item is { Versions.Count: > 1 };

        _btnScript.Enabled = item is not null;
        _btnScript.Text = several ? $"Script {item!.VersionIndex + 1}/{item.Versions.Count} \u25BE" : "Script \u25BE";
        _toolTip.SetToolTip(_btnScript, several
            ? $"{_scripts.LabelOf(item!, item!.Versions[Math.Max(0, item.VersionIndex)])}\nPick another of this video's scripts. (V)"
            : "Add another script for this video.");
    }

    /// <summary>Reads the playing video's script again, if it is one of these, whose scripts have gained axes.</summary>
    public void ScriptsWritten(IReadOnlySet<string> videos) {
        if (_current is { Scene: { } scene } current && videos.Contains(current.VideoPath)) LoadScript(current, scene);
    }

    /// <summary>Lets go of the file being played, if it is one of these, so that it can be deleted.</summary>
    public void Release(IEnumerable<PlayerItem> items) {
        if (_current is not { } playing || !items.Any(item => SamePath(item, playing))) return;

        StopPlayback();
        _current = null;
        _videoMarks = [];
        ShowNoScript();
        UpdateScriptButton();
    }

    private void ShowNoScript() {
        _overview = null;
        _scriptView.Overview = null;
        ShowMarks();
        if (_runner is { } runner) runner.Sync.Script = null;
    }

    /// <summary>The video playing, as a scan or a pick has made it, with its script if that is another one now.</summary>
    private void SetCurrent(PlayerItem item) {
        string? before = _current?.ScriptKey;
        _current = item;
        UpdateScriptButton();

        if (!string.Equals(before, item.ScriptKey, StringComparison.OrdinalIgnoreCase)) ShowScriptOf(item);
    }

    private static bool SamePath(PlayerItem a, PlayerItem b) => string.Equals(a.VideoPath, b.VideoPath, StringComparison.OrdinalIgnoreCase);

    private void ShowScriptOf(PlayerItem item) {
        ShowNoScript();
        _scriptView.EmptyMessage = item.Scene is null ? "No funscript for this video." : "Reading script...";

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
        ShowMarks();
        if (_overview is not { } overview) return;

        long length = _player.Length;
        _scriptView.Overview = overview with { DurationMs = (int)Math.Max(length, overview.DurationMs), Marks = _marks };
        ApplyScriptVisibility();
    }

    public void TogglePlay() {
        if (_player.Media is null) {
            if (SelectedItem is { } item) Play(item);
            else PlayRelative(1);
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

    public void StopPlayback() {
        _player.Stop();
        HomeDevice();
    }

    private void SeekTo(int ms) {
        _jumped = null;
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

        UpdateChapterButton();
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
        _lblMessage.Text = message;
        _lblMessage.ForeColor = Theme.ForLogLevel(level);
    }

    // --- Fullscreen and closing ---

    /// <summary>The picture and the transport only, filling the screen.</summary>
    private void ToggleFullscreen() {
        _fullscreen = !_fullscreen;

        FullscreenChanged?.Invoke(_fullscreen);

        _toolbar.Visible = !_fullscreen;
        _split.Panel1Collapsed = _fullscreen || !_chkShowQueue.Checked;
        _btnFullscreen.Text = _fullscreen ? "Exit Fullscreen" : "Fullscreen";
        ApplyScriptVisibility();
    }

    /// <summary>Homes the device and lets it go, for the window closing.</summary>
    public void Shutdown() {
        _uiTimer.Stop();
        Disconnect("Device disconnected.", Theme.MutedText);
    }

    /// <remarks>
    /// Runs once only. The window disposes its views as it closes, and anyone holding one may
    /// dispose it as well; a second <c>Stop</c> on the freed VLC player is an access violation
    /// that takes the whole app down.
    /// </remarks>
    protected override void Dispose(bool disposing) {
        if (disposing && !_disposed) {
            _disposed = true;

            _library.Changed -= LibraryChanged;
            _library.DetailsChanged -= FillQueue;

            // Normally done as the window closes, but the sync thread must not read the VLC player
            // once it is freed.
            ReleaseDevice();

            _uiTimer.Dispose();
            _toolTip.Dispose();
            _scriptMenu.Dispose();
            _chapterMenu.Dispose();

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
