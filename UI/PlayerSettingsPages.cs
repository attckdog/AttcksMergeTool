using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// The pages of <see cref="SettingsForm"/> for the library and the player: where they look for
/// videos and scripts, and how the player talks to the device.
/// </summary>
internal sealed class PlayerSettingsPages : IDisposable
{
    private static readonly Dictionary<string, string> AxisNames = new() {
        ["L0"] = "Stroke", ["L1"] = "Surge", ["L2"] = "Sway",
        ["R0"] = "Twist", ["R1"] = "Roll", ["R2"] = "Pitch"
    };

    private const int FoldersWidth = 640;

    private static readonly int[] BaudRates = [9600, 57600, 115200, 230400, 250000, 460800, 921600];

    /// <summary>A copy, for the axes the rows edit.</summary>
    private readonly PlayerSettings _settings;

    private readonly FolderListEditor _videoFolders = new() { Width = FoldersWidth };
    private readonly FolderListEditor _scriptFolders = new() { Width = FoldersWidth };
    private readonly CheckBox _chkSubfolders = NewCheckBox("Include subfolders of every folder");
    private readonly CheckBox _chkCheckOnOpen = NewCheckBox("Check the folders for changes when the player opens");
    private readonly CheckBox _chkHideCopies = NewCheckBox("Show only one of several copies of the same video");
    private readonly ComboBox _cboLayout = NewCombo(300);
    private readonly CheckBox _chkAlwaysPreview = NewCheckBox("Always play the previews of every video on show");
    private readonly CheckBox _chkPreviews = NewCheckBox("Play a short preview when you point at a video's picture");

    private readonly RemakeRow _thumbnails;
    private readonly RemakeRow _previews;

    private readonly ComboBox _cboPort = NewCombo(160);
    private readonly Button _btnRefresh = new ThemeButton { Text = "Refresh", AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
    private readonly ComboBox _cboBaud = NewCombo(120);
    private readonly CheckBox _chkDtrRts = NewCheckBox("Raise DTR/RTS when connecting");
    private readonly NumericUpDown _numRate = NewNumeric(10, 200);
    private readonly NumericUpDown _numOffset = NewNumeric(-1000, 1000);

    private readonly ComboBox _cboCurve = NewCombo(300);
    private readonly CheckBox _chkAutoHome = NewCheckBox("Ease the device to rest when the script stops driving it");
    private readonly NumericUpDown _numHomeDelay = NewSeconds(60);
    private readonly NumericUpDown _numHomeDuration = NewSeconds(30);
    private readonly CheckBox _chkHomeDuringHolds = NewCheckBox("Also during a long hold inside the script");
    private readonly CheckBox _chkMotionWithoutScript = NewCheckBox("Run motion on videos with no script at all");

    private sealed record AxisRow(AxisRange Axis, CheckBox Enabled, AxisLimitSlider Limits, Button Preview,
        NumericUpDown Rest, NumericUpDown Scale, NumericUpDown SpeedLimit, NumericUpDown Offset, CheckBox Invert);

    private readonly List<AxisRow> _axisRows = [];
    private readonly List<(AxisRange Axis, Label Summary)> _motionSummaries = [];

    private static readonly (ScriptCurve Curve, string Caption)[] Curves = [
        (ScriptCurve.Smooth, "Smooth (eases into each turn)"),
        (ScriptCurve.Linear, "Linear (straight lines)")
    ];

    private static readonly (LibraryLayout Layout, string Caption)[] Layouts = [
        (LibraryLayout.List, "List, with small pictures"),
        (LibraryLayout.Grid, "Grid, with large pictures")
    ];

    private readonly IReadOnlyCollection<string> _videoExtensions;
    private readonly Func<DeviceSync?> _device;

    /// <summary>Notices the device coming or going, which can happen while the settings are open.</summary>
    private readonly System.Windows.Forms.Timer _deviceTimer = new() { Interval = 250 };

    private AxisRow? _previewing;
    private DeviceSync? _previewDevice;

    /// <param name="videoExtensions">The video extensions the player's saved library was listed with.</param>
    /// <param name="device">The connected device, or null while there is none.</param>
    public PlayerSettingsPages(PlayerSettings settings, IReadOnlyCollection<string> videoExtensions, Func<DeviceSync?> device, ThumbnailRemaker thumbnails, ThumbnailRemaker previews) {
        _device = device;
        _thumbnails = new RemakeRow(thumbnails, "Force Generate Thumbnails");
        _previews = new RemakeRow(previews, "Force Generate Previews");
        _settings = settings.Clone();
        _videoExtensions = videoExtensions;

        foreach (int rate in BaudRates) _cboBaud.Items.Add(rate.ToString());
        foreach ((ScriptCurve _, string caption) in Curves) _cboCurve.Items.Add(caption);
        foreach ((LibraryLayout _, string caption) in Layouts) _cboLayout.Items.Add(caption);

        var defaults = new PlayerSettings();
        Pages = [
            ("Library", BuildLibraryPage(), () => LoadLibrary(defaults)),
            ("Device", BuildDevicePage(), () => LoadDevice(defaults)),
            ("Axes", BuildAxesPage(), () => LoadAxes(defaults)),
            ("Motion", BuildMotionPage(), () => LoadMotion(defaults))
        ];

        _videoFolders.Folders = _settings.VideoFolders;
        _scriptFolders.Folders = _settings.ScriptFolders;
        FillPorts(_settings.SerialPort);
        LoadLibrary(_settings);
        LoadDevice(_settings);
        LoadAxes(_settings);
        LoadMotion(_settings);

        UpdatePreviewButtons();
        _deviceTimer.Tick += (_, _) => UpdatePreviewButtons();
        _deviceTimer.Start();
    }

    /// <summary>The pages in order, each with what puts its settings back to their defaults.</summary>
    public IReadOnlyList<(string Caption, Panel Page, Action Reset)> Pages { get; }

    private Panel BuildLibraryPage() {
        TableLayoutPanel grid = NewGrid();

        AddRow(grid, "Video folders:", _videoFolders);
        AddRow(grid, "Funscript folders:", _scriptFolders);
        AddHint(grid, "Funscripts beside the videos are always found. A script belongs to a video by name, wherever each sits.");
        AddRow(grid, string.Empty, _chkSubfolders);
        AddRow(grid, string.Empty, _chkCheckOnOpen);
        AddHint(grid, "The library is saved between sessions. The check reads only folder dates, so it is quick; Rescan lists every folder again.");
        AddRow(grid, string.Empty, _chkHideCopies);
        AddHint(grid, "Copies are found by what is in them, whatever they are called. The one with the most script axes is shown. " +
            "No file is changed; to remove copies and keep their scripts, use Find Duplicate Videos under Tools, Bulk Operations.");

        _cboLayout.DropDownStyle = ComboBoxStyle.DropDownList;
        AddRow(grid, "Show videos as:", _cboLayout);
        AddRow(grid, "Moving previews:", _chkPreviews);
        AddRow(grid, string.Empty, _chkAlwaysPreview);
        _chkAlwaysPreview.CheckedChanged += (_, _) => _chkPreviews.Enabled = !_chkAlwaysPreview.Checked;
        AddHint(grid, "A preview is an animated GIF, made the first time it is to be shown, which takes a second or so, and then kept. Each takes up to about 1 MB of disk space. " +
            "Playing every one on show uses more memory and processor time, and those missing are made one after another, except while a video plays.");

        AddRow(grid, "Make again:", _thumbnails.Panel);
        AddRow(grid, string.Empty, _previews.Panel);
        AddHint(grid, "Makes the picture, or the moving preview, of every video in the library, replacing those there are. It starts at once, without OK, and goes on in the background after you close this. " +
            "It waits while a video plays. Previews take longer than thumbnails, and about half a gigabyte of disk space for every 1,000 videos.");

        return NewPage(grid);
    }

    /// <summary>A button that has every picture of a kind made again, or stops that, and how far it is.</summary>
    private sealed class RemakeRow : IDisposable
    {
        private readonly ThumbnailRemaker _remaker;
        private readonly string _caption;
        private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(FoldersWidth - 240, 0), UseMnemonic = false, ForeColor = Theme.MutedText, Margin = new Padding(8, 10, 0, 4) };

        public RemakeRow(ThumbnailRemaker remaker, string caption) {
            _remaker = remaker;
            _caption = caption;
            Panel = Row(Button, _status);

            Button.Click += (_, _) => {
                if (_remaker.Running) _remaker.Stop();
                else _ = _remaker.StartAsync();
            };
            _remaker.Changed += ShowStatus;
            ShowStatus();
        }

        public Button Button { get; } = new ThemeButton { Width = 230, Height = 30, Margin = new Padding(0, 4, 0, 4) };

        public FlowLayoutPanel Panel { get; }

        private void ShowStatus() {
            Button.Text = _remaker.Running ? "Stop" : _caption;
            _status.Text = _remaker.Status;
        }

        public void Dispose() => _remaker.Changed -= ShowStatus;
    }

    private Panel BuildDevicePage() {
        TableLayoutPanel grid = NewGrid();

        _btnRefresh.Click += (_, _) => FillPorts(_cboPort.Text);

        AddHeading(grid, "Connection (TCode over USB serial)");
        AddRow(grid, "COM port:", Row(_cboPort, _btnRefresh));
        AddRow(grid, "Baud rate:", _cboBaud);
        AddRow(grid, string.Empty, _chkDtrRts);
        AddHint(grid, "Leave off unless the device ignores commands: on many ESP32 boards, the SR6's included, raising them restarts the board.");
        AddRow(grid, "Updates per second:", _numRate);
        AddRow(grid, "Script offset (ms):", _numOffset);
        AddHint(grid, "Positive sends each position earlier, to make up for a device that lags behind the picture.");
        _cboCurve.DropDownStyle = ComboBoxStyle.DropDownList;
        AddRow(grid, "Curve between points:", _cboCurve);
        AddHint(grid, "Smooth slows the device into and out of each turn rather than reversing at full speed, and never goes past a point the script wrote.");

        AddHeading(grid, "Auto-home");
        AddRow(grid, string.Empty, _chkAutoHome);
        AddRow(grid, "After (seconds):", _numHomeDelay);
        AddRow(grid, "Taking (seconds):", _numHomeDuration);
        AddRow(grid, string.Empty, _chkHomeDuringHolds);
        AddHint(grid, "When paused, before the script starts or after it ends, each axis is left alone this long, then moved to its rest position. It eases back in when the script picks up again.");

        return NewPage(grid);
    }

    private Panel BuildAxesPage() {
        TableLayoutPanel grid = NewGrid();

        AddWideHint(grid, "Untick an axis to leave it alone. Drag the two bars to set the part of its travel a script's 0 to 100 is spread over. " +
            "With the device connected, Preview adds a marker to drag between them: the device follows it, slowly, and the other axes hold still. " +
            "Rest is where homing takes it. Scale grows or shrinks each stroke about the rest position (100% leaves it as written). " +
            "Max speed caps movement in percent of travel per second - a fast stroke is 400 to 600 - and 0 means no limit. " +
            "Offset is added to the script offset on the Device page, for that axis alone.");

        foreach (AxisRange axis in _settings.Axes) {
            string name = NameOf(axis);
            CheckBox enabled = NewCheckBox(name);
            enabled.Width = enabled.LogicalToDeviceUnits(90);
            enabled.AutoSize = false;
            enabled.Height = enabled.Font.Height + enabled.LogicalToDeviceUnits(6);
            enabled.Margin = new Padding(0, 13, 6, 6);

            var limits = new AxisLimitSlider { AccessibleName = $"{name} limits", Margin = new Padding(0, 0, 4, 4) };
            var preview = new ThemeButton {
                Text = "Preview",
                Width = 90,
                Height = 30,
                Margin = new Padding(0, 10, 0, 0)
            };

            var row = new AxisRow(axis, enabled, limits, preview, NewAxisNumeric(0, 100),
                NewAxisNumeric(PlayerSettings.MinScale, PlayerSettings.MaxScale), NewAxisNumeric(0, PlayerSettings.MaxSpeedLimit), NewAxisNumeric(-1000, 1000), NewCheckBox("Invert"));
            row.Invert.Margin = new Padding(12, 13, 0, 6);

            preview.Click += (_, _) => TogglePreview(row);
            limits.MarkerMoved += (_, _) => _previewDevice?.Preview(axis.Axis, limits.Marker);
            enabled.CheckedChanged += (_, _) => UpdatePreviewButtons();

            _axisRows.Add(row);
            AddWideRow(grid, CentredRow(enabled, limits, preview, AxisCaption("Rest"), row.Rest,
                AxisCaption("Scale %"), row.Scale, AxisCaption("Max speed"), row.SpeedLimit, AxisCaption("Offset ms"), row.Offset, row.Invert));
        }

        return NewPage(grid);
    }

    private Panel BuildMotionPage() {
        TableLayoutPanel grid = NewGrid();

        AddWideHint(grid, "Motion makes up movement for an axis the scene has no script for - slow random twist on a stroke-only script, say - " +
            "and can fill the long gaps in one it has. It goes through the axis's range, rest, scale, invert and speed limit on the Axes page.");

        foreach (AxisRange axis in _settings.Axes) {
            string name = NameOf(axis);

            var summary = new Label { Text = MotionSummary(axis.Motion), AutoSize = true, Margin = new Padding(12, 8, 6, 0) };
            var change = new ThemeButton {
                Text = "Change...",
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 3)
            };
            change.Click += (_, _) => EditMotion(axis, name, summary);
            _motionSummaries.Add((axis, summary));

            AddWideRow(grid, Row(new Label { Text = name, Width = 110, Margin = new Padding(0, 8, 0, 0) }, change, summary));
        }

        AddWideRow(grid, _chkMotionWithoutScript);

        return NewPage(grid);
    }

    /// <summary>Tooltips for what the notes on the pages leave unsaid.</summary>
    public void AddToolTips(Tips tips) {
        tips.SetToolTip(_videoFolders, "Every video in these folders is in your library.");
        tips.SetToolTip(_scriptFolders, "Searched for funscripts, as well as the video folders.");
        tips.SetToolTip(_chkSubfolders, "Searches every folder under those listed, not just their top level.");
        tips.SetToolTip(_chkCheckOnOpen, "Finds videos and scripts added since last time. Turn off if your folders are slow to read; Rescan in the library still finds them.");
        tips.SetToolTip(_chkHideCopies, "Point at a video in the library to see where its hidden copies are. Playlists still show every video you put in them.");
        tips.SetToolTip(_cboLayout, "How the library lays out your videos. The grid has larger pictures, and the list fits more on a line about each video.");
        tips.SetToolTip(_chkAlwaysPreview, "The pictures of all the videos you can see move, without pointing at them.");
        tips.SetToolTip(_chkPreviews, "Shows five moments from along the video.");

        tips.SetToolTip(_thumbnails.Button, "For pictures that are missing, wrong or out of date. Missing ones are also made by themselves. If you stop it, the rest keep the pictures they have.");
        tips.SetToolTip(_previews.Button, "Makes them all ahead of time, so that none has to be waited for when you point at a picture. Those missing are made first, so you can stop it and carry on another day.");
        tips.SetToolTip(_cboPort, "The port your device is plugged into. If you are not sure which, unplug it, click Refresh and see which one goes away.");
        tips.SetToolTip(_btnRefresh, "Lists the ports again, after plugging the device in.");
        tips.SetToolTip(_cboBaud, "The speed of the connection. It has to match the device's firmware: 115200 for an SR6, unless you changed it.");
        tips.SetToolTip(_chkDtrRts, "Two signal lines of the serial port, which some boards take as a reset.");
        tips.SetToolTip(_numRate, "How many positions are sent each second. More is smoother, as far as the device can keep up.");
        tips.SetToolTip(_numOffset, "Can be changed while a video plays with the , and . keys.");
        tips.SetToolTip(_cboCurve, "How the device moves from one point of the script to the next.");
        tips.SetToolTip(_chkAutoHome, "Off, the device stays where the script left it.");
        tips.SetToolTip(_numHomeDelay, "How long to wait before moving to rest.");
        tips.SetToolTip(_numHomeDuration, "How long the move to rest takes. Longer is gentler.");
        tips.SetToolTip(_chkHomeDuringHolds, "Also goes to rest when the script itself holds an axis still for longer than the wait above.");
        tips.SetToolTip(_chkMotionWithoutScript, "Off, a video without a script leaves the device still.");

        foreach (AxisRow row in _axisRows) {
            tips.SetToolTip(row.Enabled, "Untick to never move this axis.");
            tips.SetToolTip(row.Limits, "Drag the two bars to set how far this axis may travel. The script is fitted between them.");
            tips.SetToolTip(row.Preview, "Tries the limits out: drag the marker, and the device follows slowly.");
            tips.SetToolTip(row.Rest, "Where homing takes this axis, from 0 to 100. 50 is the middle.");
            tips.SetToolTip(row.Scale, "Makes every movement smaller or larger about the rest position. 100% leaves it as written.");
            tips.SetToolTip(row.SpeedLimit, "The fastest this axis may move, in percent of its travel per second. 0 is no limit.");
            tips.SetToolTip(row.Offset, "Added to the script offset on the Device page. Positive moves this axis earlier.");
            tips.SetToolTip(row.Invert, "Turns this axis the other way round, if it moves opposite to the picture.");

            // The words before the numbers, for the numbers' own tips.
            Control[] parts = [.. row.Enabled.Parent!.Controls.Cast<Control>()];
            for (int i = 0; i + 1 < parts.Length; i++) {
                if (parts[i] is Label caption) tips.SetToolTip(caption, tips.GetToolTip(parts[i + 1]));
            }
        }

        foreach ((AxisRange _, Label summary) in _motionSummaries) tips.SetToolTip(summary.Parent!.Controls[1], "Chooses how this axis moves when the script does not say.");
    }

    private static string NameOf(AxisRange axis) => AxisNames.TryGetValue(axis.Axis, out string? friendly) ? $"{axis.Axis} {friendly}" : axis.Axis;

    // --- Settings to controls and back ---

    /// <remarks>Without the folders: they are the user's own, and have no default to go back to.</remarks>
    private void LoadLibrary(PlayerSettings settings) {
        _chkSubfolders.Checked = settings.IncludeSubfolders;
        _chkCheckOnOpen.Checked = settings.CheckForChangesOnOpen;
        _chkHideCopies.Checked = settings.HideCopies;
        _cboLayout.SelectedIndex = Math.Max(0, Array.FindIndex(Layouts, entry => entry.Layout == settings.Layout));
        _chkPreviews.Checked = settings.AnimatedPreviews;
        _chkAlwaysPreview.Checked = settings.AlwaysPlayPreviews;
    }

    /// <remarks>Without the port, for the same reason.</remarks>
    private void LoadDevice(PlayerSettings settings) {
        _cboBaud.Text = settings.BaudRate.ToString();
        _chkDtrRts.Checked = settings.DtrRts;
        _numRate.Value = settings.UpdateRateHz;
        _numOffset.Value = settings.OffsetMs;
        _cboCurve.SelectedIndex = Math.Max(0, Array.FindIndex(Curves, entry => entry.Curve == settings.Curve));

        _chkAutoHome.Checked = settings.AutoHome;
        _numHomeDelay.Value = settings.AutoHomeDelayMs / 1000m;
        _numHomeDuration.Value = settings.AutoHomeDurationMs / 1000m;
        _chkHomeDuringHolds.Checked = settings.AutoHomeDuringHolds;
    }

    private void LoadAxes(PlayerSettings settings) {
        StopPreview();

        foreach (AxisRow row in _axisRows) {
            if (settings.Axes.Find(axis => axis.Axis == row.Axis.Axis) is not { } from) continue;

            row.Enabled.Checked = from.Enabled;
            row.Limits.SetLimits(from.Min, from.Max);
            row.Rest.Value = from.Rest;
            row.Scale.Value = from.Scale;
            row.SpeedLimit.Value = from.SpeedLimit;
            row.Offset.Value = from.OffsetMs;
            row.Invert.Checked = from.Invert;
        }

        UpdatePreviewButtons();
    }

    private void LoadMotion(PlayerSettings settings) {
        _chkMotionWithoutScript.Checked = settings.MotionWithoutScript;

        foreach ((AxisRange axis, Label summary) in _motionSummaries) {
            if (settings.Axes.Find(other => other.Axis == axis.Axis) is not { } from) continue;

            axis.Motion = from.Motion.Clone();
            summary.Text = MotionSummary(axis.Motion);
        }
    }

    /// <summary>
    /// Writes what the pages hold to <paramref name="settings"/>, and nothing else: the playlists, tags and
    /// linked scripts in it may have changed since the pages were filled.
    /// </summary>
    public void ApplyTo(PlayerSettings settings) {
        settings.VideoFolders = [.. _videoFolders.Folders];
        settings.ScriptFolders = [.. _scriptFolders.Folders];
        settings.IncludeSubfolders = _chkSubfolders.Checked;
        settings.CheckForChangesOnOpen = _chkCheckOnOpen.Checked;
        settings.HideCopies = _chkHideCopies.Checked;
        settings.Layout = Layouts[Math.Max(0, _cboLayout.SelectedIndex)].Layout;
        settings.AnimatedPreviews = _chkPreviews.Checked;
        settings.AlwaysPlayPreviews = _chkAlwaysPreview.Checked;

        settings.SerialPort = _cboPort.Text.Trim();
        settings.BaudRate = int.TryParse(_cboBaud.Text, out int baud) ? baud : PlayerSettings.DefaultBaudRate;
        settings.DtrRts = _chkDtrRts.Checked;
        settings.UpdateRateHz = (int)_numRate.Value;
        settings.OffsetMs = (int)_numOffset.Value;

        settings.Curve = Curves[Math.Max(0, _cboCurve.SelectedIndex)].Curve;
        settings.AutoHome = _chkAutoHome.Checked;
        settings.AutoHomeDelayMs = (int)(_numHomeDelay.Value * 1000);
        settings.AutoHomeDurationMs = (int)(_numHomeDuration.Value * 1000);
        settings.AutoHomeDuringHolds = _chkHomeDuringHolds.Checked;
        settings.MotionWithoutScript = _chkMotionWithoutScript.Checked;

        foreach (AxisRow row in _axisRows) {
            row.Axis.Enabled = row.Enabled.Checked;
            row.Axis.Min = row.Limits.Min;
            row.Axis.Max = row.Limits.Max;
            row.Axis.Rest = (int)row.Rest.Value;
            row.Axis.Scale = (int)row.Scale.Value;
            row.Axis.SpeedLimit = (int)row.SpeedLimit.Value;
            row.Axis.OffsetMs = (int)row.Offset.Value;
            row.Axis.Invert = row.Invert.Checked;
        }

        settings.Axes = [.. _settings.Axes.Select(axis => axis.Clone())];
    }

    // --- Limit preview ---

    private void TogglePreview(AxisRow row) {
        bool stop = _previewing == row;
        StopPreview();

        if (!stop && _device() is { } device) {
            _previewing = row;
            _previewDevice = device;

            // From where the axis is, so it moves at once only if it is outside the limits.
            row.Limits.StartPreview(device.PositionOf(row.Axis.Axis) ?? (row.Limits.Min + row.Limits.Max) / 2.0);
            device.Preview(row.Axis.Axis, row.Limits.Marker);
            row.Limits.Focus();
        }

        UpdatePreviewButtons();
    }

    /// <summary>Lets go of the device, if an axis is being tried out on it.</summary>
    public void StopPreview() {
        _previewing?.Limits.StopPreview();
        _previewDevice?.StopPreview();
        _previewing = null;
        _previewDevice = null;
    }

    /// <summary>Offers a preview on each axis in use while a device is connected, and ends one that has lost its device.</summary>
    private void UpdatePreviewButtons() {
        DeviceSync? device = _device();
        if (_previewing is { } current && (device != _previewDevice || !current.Enabled.Checked)) StopPreview();

        foreach (AxisRow row in _axisRows) {
            bool active = _previewing == row;
            row.Preview.Visible = device is not null;
            row.Preview.Enabled = row.Enabled.Checked;
            row.Preview.Text = active ? "Stop" : "Preview";
            row.Preview.BackColor = active ? Theme.ConfirmAction : Theme.SecondaryAction;
        }
    }

    /// <summary>To be called as the window closes. The pages themselves go with it.</summary>
    public void Dispose() {
        _thumbnails.Dispose();
        _previews.Dispose();
        _deviceTimer.Dispose();
        StopPreview();
    }

    private void EditMotion(AxisRange axis, string name, Label summary) {
        ScriptCurve curve = _cboCurve.SelectedIndex >= 0 ? Curves[_cboCurve.SelectedIndex].Curve : _settings.Curve;

        using var form = new MotionSettingsForm(axis.Motion, axis.Axis, name, curve, LearnPatternsAsync);
        if (form.ShowDialog(summary.FindForm()) != DialogResult.OK) return;

        axis.Motion = form.Result;
        summary.Text = MotionSummary(axis.Motion);
    }

    /// <summary>
    /// Learns motion patterns from every script in the folders as they stand in this window, and
    /// saves them for the player. Nothing found leaves the patterns learned before in place.
    /// </summary>
    private Task<MotionPatternLibrary> LearnPatternsAsync(IProgress<PatternLearningProgress> progress, CancellationToken cancellationToken) {
        var source = new PlayerSettings {
            VideoFolders = [.. _videoFolders.Folders],
            ScriptFolders = [.. _scriptFolders.Folders],
            IncludeSubfolders = _chkSubfolders.Checked
        };

        return Task.Run(async () => {
            // The player's saved listing makes this quick; it is only read here, never saved.
            LibraryIndex index = LibraryIndex.Load(MergeOptions.ResolvePath(LibraryIndex.DefaultFileName), _videoExtensions);
            PlayerLibraryScan scan = PlayerLibrary.Refresh(index, source, cancellationToken: cancellationToken);
            MotionPatternLibrary library = await MotionPatternLibrary.LearnAsync(scan.Files?.Keys ?? [], progress, cancellationToken);

            if (library.Phrases.Count > 0) library.Save(MergeOptions.ResolvePath(MotionPatternLibrary.DefaultFileName));
            return library;
        }, cancellationToken);
    }

    /// <summary>The motion in a line: "Sine, 2.9 s cycle, 2-100, fills gaps of 1 s or more".</summary>
    internal static string MotionSummary(MotionSettings motion) {
        if (motion.Kind == MotionKind.None) return "None - follows its script only";

        string seconds = (motion.PeriodMs / 1000.0).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);

        string what = motion.Kind switch {
            MotionKind.Pattern => $"{ShapeName(motion.Shape)}, {seconds} s cycle",
            MotionKind.Random => $"Random, new position about every {seconds} s",
            MotionKind.Curve => $"Drawn curve, {seconds} s cycle",
            MotionKind.Learned => "Learned from your scripts, follows the stroke",
            _ => motion.ScriptPath.Length == 0 ? "Looped script - none chosen" : $"Looped {Path.GetFileName(motion.ScriptPath)} at {motion.SpeedPercent}%"
        };

        string range = motion.Min == 0 && motion.Max == 100 ? "full range" : $"{motion.Min}-{motion.Max}";
        string gaps = motion.FillGaps ? $"fills gaps of {(motion.MinGapMs / 1000.0).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture)} s or more" : "only where there is no script";

        return $"{what}, {range}, {gaps}";
    }

    private static string ShapeName(PatternShape shape) => shape switch {
        PatternShape.DoubleBounce => "Double bounce",
        PatternShape.SharpBounce => "Sharp bounce",
        _ => shape.ToString()
    };

    private void FillPorts(string current) {
        _cboPort.Items.Clear();
        foreach (string port in SerialTCodeLink.PortNames()) _cboPort.Items.Add(port);

        // Never guessed: COM1 is usually a port built into the PC, not the device.
        _cboPort.Text = current;
    }

    // --- Layout helpers ---

    private static TableLayoutPanel NewGrid() {
        var grid = new TableLayoutPanel {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Padding = new Padding(0, 0, 20, 10)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, SettingsForm.CaptionWidth));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        return grid;
    }

    private static Panel NewPage(TableLayoutPanel grid) {
        var page = new Panel { AutoScroll = true };
        page.Controls.Add(grid);

        return page;
    }

    private static void AddHeading(TableLayoutPanel grid, string text) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var heading = new Label {
            Text = text,
            AutoSize = true,
            Font = new Font(Control.DefaultFont.FontFamily, 11F, FontStyle.Bold),
            Margin = new Padding(0, 14, 0, 6)
        };

        grid.Controls.Add(heading, 0, row);
        grid.SetColumnSpan(heading, 2);
    }

    private static void AddRow(TableLayoutPanel grid, string caption, Control input) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        grid.Controls.Add(new Label { Text = caption, AutoSize = true, Margin = new Padding(0, 8, 6, 0) }, 0, row);
        grid.Controls.Add(input, 1, row);
    }

    /// <summary>A note across both columns, for the top of a page.</summary>
    private static void AddWideHint(TableLayoutPanel grid, string text) => AddWideRow(grid, new Label {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(860, 0),
        ForeColor = Theme.MutedText,
        Margin = new Padding(0, 6, 0, 14)
    });

    /// <summary>A row across both columns, for one too wide to sit beside a caption.</summary>
    private static void AddWideRow(TableLayoutPanel grid, Control input) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(input, 0, row);
        grid.SetColumnSpan(input, 2);
    }

    private static void AddHint(TableLayoutPanel grid, string text) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        grid.Controls.Add(new Label {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            ForeColor = Theme.MutedText,
            Margin = new Padding(0, 0, 0, 10)
        }, 1, row);
    }

    /// <summary>A row with each control in the middle of it, whatever their heights.</summary>
    private static FlowLayoutPanel CentredRow(params Control[] controls) {
        foreach (Control control in controls) {
            control.Anchor = AnchorStyles.None;
            control.Margin = new Padding(control.Margin.Left, 0, control.Margin.Right, 0);
        }

        return Row(controls);
    }

    private static FlowLayoutPanel Row(params Control[] controls) {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static CheckBox NewCheckBox(string caption) => new() {
        Text = caption,
        AutoSize = true,
        Margin = new Padding(0, 6, 6, 6)
    };

    private static ComboBox NewCombo(int width) => new() {
        Width = width,
        FlatStyle = FlatStyle.Flat,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        Margin = new Padding(0, 4, 6, 4)
    };

    private static NumericUpDown NewNumeric(int minimum, int maximum) => new() {
        Minimum = minimum,
        Maximum = maximum,
        Width = 90,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 4)
    };

    private static NumericUpDown NewAxisNumeric(int minimum, int maximum) {
        NumericUpDown input = NewNumeric(minimum, maximum);
        input.Width = 62;
        input.Margin = new Padding(0, 11, 6, 4);
        return input;
    }

    private static NumericUpDown NewSeconds(int maximum) {
        NumericUpDown input = NewNumeric(0, maximum);
        input.DecimalPlaces = 1;
        input.Increment = 0.5m;
        return input;
    }

    private static Label AxisCaption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(12, 15, 4, 0) };
}
