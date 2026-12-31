using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// Where the player looks for videos and scripts, and how it talks to the device. Edits a
/// copy, handed back as <see cref="Result"/> on OK.
/// </summary>
public sealed class PlayerSettingsForm : Form
{
    private static readonly Dictionary<string, string> AxisNames = new() {
        ["L0"] = "Stroke", ["L1"] = "Surge", ["L2"] = "Sway",
        ["R0"] = "Twist", ["R1"] = "Roll", ["R2"] = "Pitch"
    };

    private static readonly int[] BaudRates = [9600, 57600, 115200, 230400, 250000, 460800, 921600];

    private readonly PlayerSettings _settings;

    private readonly FolderListEditor _videoFolders = new() { Dock = DockStyle.Fill };
    private readonly FolderListEditor _scriptFolders = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _chkSubfolders = NewCheckBox("Include subfolders of every folder");
    private readonly CheckBox _chkCheckOnOpen = NewCheckBox("Check the folders for changes when the player opens");
    private readonly CheckBox _chkPreviews = NewCheckBox("Play a short preview when you point at a video's picture");

    private readonly ComboBox _cboPort = NewCombo(160);
    private readonly ComboBox _cboBaud = NewCombo(120);
    private readonly CheckBox _chkDtrRts = NewCheckBox("Raise DTR/RTS when connecting");
    private readonly NumericUpDown _numRate = NewNumeric(10, 200);
    private readonly NumericUpDown _numOffset = NewNumeric(-1000, 1000);

    private readonly ComboBox _cboCurve = NewCombo(260);
    private readonly CheckBox _chkAutoHome = NewCheckBox("Ease the device to rest when the script stops driving it");
    private readonly NumericUpDown _numHomeDelay = NewSeconds(60);
    private readonly NumericUpDown _numHomeDuration = NewSeconds(30);
    private readonly CheckBox _chkHomeDuringHolds = NewCheckBox("Also during a long hold inside the script");
    private readonly CheckBox _chkMotionWithoutScript = NewCheckBox("Run motion on videos with no script at all");

    private sealed record AxisRow(AxisRange Axis, CheckBox Enabled, AxisLimitSlider Limits, Button Preview,
        NumericUpDown Rest, NumericUpDown Scale, NumericUpDown SpeedLimit, NumericUpDown Offset, CheckBox Invert);

    private readonly List<AxisRow> _axisRows = [];

    private static readonly (ScriptCurve Curve, string Caption)[] Curves = [
        (ScriptCurve.Smooth, "Smooth (eases into each turn)"),
        (ScriptCurve.Linear, "Linear (straight lines)")
    ];

    private readonly IReadOnlyCollection<string> _videoExtensions;
    private readonly Func<DeviceSync?> _device;

    /// <summary>Notices the device coming or going, which can happen while this window is open.</summary>
    private readonly System.Windows.Forms.Timer _deviceTimer = new() { Interval = 250 };

    private AxisRow? _previewing;
    private DeviceSync? _previewDevice;

    /// <param name="videoExtensions">The video extensions the player's saved library was listed with.</param>
    /// <param name="device">The connected device, or null while there is none.</param>
    public PlayerSettingsForm(PlayerSettings settings, IReadOnlyCollection<string> videoExtensions, Func<DeviceSync?> device) {
        _device = device;
        _settings = settings.Clone();
        _videoExtensions = videoExtensions;
        BuildUi();
        LoadControls();

        UpdatePreviewButtons();
        _deviceTimer.Tick += (_, _) => UpdatePreviewButtons();
        _deviceTimer.Start();
    }

    /// <summary>The edited settings, once OK is pressed.</summary>
    public PlayerSettings Result => _settings;

    private void BuildUi() {
        Text = "Player Settings";
        Size = new Size(1340, 900);
        MinimumSize = new Size(700, 600);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        var grid = new TableLayoutPanel {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Padding = new Padding(15, 10, 20, 10)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        AddHeading(grid, "Library");
        AddRow(grid, "Video folders:", _videoFolders);
        AddRow(grid, "Funscript folders:", _scriptFolders);
        AddHint(grid, "Funscripts beside the videos are always found. A script belongs to a video by name, wherever each sits.");
        AddRow(grid, string.Empty, _chkSubfolders);
        AddRow(grid, string.Empty, _chkCheckOnOpen);
        AddHint(grid, "The library is saved between sessions. The check reads only folder dates, so it is quick; Rescan lists every folder again.");
        AddRow(grid, string.Empty, _chkPreviews);
        AddHint(grid, "A preview is an animated GIF, made the first time you point at a video, which takes a second or so, and then kept. Each takes up to about 1 MB of disk space.");

        AddHeading(grid, "Device (TCode over USB serial)");

        var refresh = new ThemeButton {
            Text = "Refresh",
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 4)
        };
        refresh.Click += (_, _) => FillPorts(_cboPort.Text);

        AddRow(grid, "COM port:", Row(_cboPort, refresh));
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

        AddHeading(grid, "Axes");
        AddHint(grid, "Untick an axis to leave it alone. Drag the two bars to set the part of its travel a script's 0 to 100 is spread over. " +
            "With the device connected, Preview adds a marker to drag between them: the device follows it, slowly, and the other axes hold still. " +
            "Rest is where homing takes it. Scale grows or shrinks each stroke about the rest position (100% leaves it as written). " +
            "Max speed caps movement in percent of travel per second - a fast stroke is 400 to 600 - and 0 means no limit. " +
            "Offset is added to the script offset above, for that axis alone.");

        foreach (AxisRange axis in _settings.Axes) {
            string name = AxisNames.TryGetValue(axis.Axis, out string? friendly) ? $"{axis.Axis} {friendly}" : axis.Axis;
            CheckBox enabled = NewCheckBox(name);
            enabled.Width = LogicalToDeviceUnits(90);
            enabled.AutoSize = false;
            enabled.Height = enabled.Font.Height + LogicalToDeviceUnits(6);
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

        AddHeading(grid, "Motion");
        AddHint(grid, "Motion makes up movement for an axis the scene has no script for - slow random twist on a stroke-only script, say - " +
            "and can fill the long gaps in one it has. It goes through the axis's range, rest, scale, invert and speed limit above.");

        foreach (AxisRange axis in _settings.Axes) {
            string name = AxisNames.TryGetValue(axis.Axis, out string? friendly) ? $"{axis.Axis} {friendly}" : axis.Axis;

            var summary = new Label { Text = MotionSummary(axis.Motion), AutoSize = true, Margin = new Padding(12, 8, 6, 0) };
            var change = new ThemeButton {
                Text = "Change...",
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 3)
            };
            change.Click += (_, _) => EditMotion(axis, name, summary);

            AddRow(grid, string.Empty, Row(new Label { Text = name, Width = 110, Margin = new Padding(0, 8, 0, 0) }, change, summary));
        }

        AddRow(grid, string.Empty, _chkMotionWithoutScript);

        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        page.Controls.Add(grid);

        var ok = NewButton("OK", Theme.PrimaryAction);
        ok.Click += (_, _) => {
            Save();
            DialogResult = DialogResult.OK;
        };

        var cancel = NewButton("Cancel", Theme.SecondaryAction);
        cancel.DialogResult = DialogResult.Cancel;

        AcceptButton = ok;
        CancelButton = cancel;

        var bar = new BarPanel(DockStyle.Bottom);
        bar.Controls.AddRange([ok, cancel]);

        Controls.Add(page);
        Controls.Add(bar);
    }

    private void LoadControls() {
        _videoFolders.Folders = _settings.VideoFolders;
        _scriptFolders.Folders = _settings.ScriptFolders;
        _chkSubfolders.Checked = _settings.IncludeSubfolders;
        _chkCheckOnOpen.Checked = _settings.CheckForChangesOnOpen;
        _chkPreviews.Checked = _settings.AnimatedPreviews;

        FillPorts(_settings.SerialPort);

        foreach (int rate in BaudRates) _cboBaud.Items.Add(rate.ToString());
        _cboBaud.Text = _settings.BaudRate.ToString();

        _chkDtrRts.Checked = _settings.DtrRts;
        _numRate.Value = _settings.UpdateRateHz;
        _numOffset.Value = _settings.OffsetMs;

        foreach ((ScriptCurve _, string caption) in Curves) _cboCurve.Items.Add(caption);
        _cboCurve.SelectedIndex = Math.Max(0, Array.FindIndex(Curves, entry => entry.Curve == _settings.Curve));

        _chkAutoHome.Checked = _settings.AutoHome;
        _numHomeDelay.Value = _settings.AutoHomeDelayMs / 1000m;
        _numHomeDuration.Value = _settings.AutoHomeDurationMs / 1000m;
        _chkHomeDuringHolds.Checked = _settings.AutoHomeDuringHolds;
        _chkMotionWithoutScript.Checked = _settings.MotionWithoutScript;

        foreach (AxisRow row in _axisRows) {
            row.Enabled.Checked = row.Axis.Enabled;
            row.Limits.SetLimits(row.Axis.Min, row.Axis.Max);
            row.Rest.Value = row.Axis.Rest;
            row.Scale.Value = row.Axis.Scale;
            row.SpeedLimit.Value = row.Axis.SpeedLimit;
            row.Offset.Value = row.Axis.OffsetMs;
            row.Invert.Checked = row.Axis.Invert;
        }
    }

    private void Save() {
        _settings.VideoFolders = [.. _videoFolders.Folders];
        _settings.ScriptFolders = [.. _scriptFolders.Folders];
        _settings.IncludeSubfolders = _chkSubfolders.Checked;
        _settings.CheckForChangesOnOpen = _chkCheckOnOpen.Checked;
        _settings.AnimatedPreviews = _chkPreviews.Checked;

        _settings.SerialPort = _cboPort.Text.Trim();
        _settings.BaudRate = int.TryParse(_cboBaud.Text, out int baud) ? baud : PlayerSettings.DefaultBaudRate;
        _settings.DtrRts = _chkDtrRts.Checked;
        _settings.UpdateRateHz = (int)_numRate.Value;
        _settings.OffsetMs = (int)_numOffset.Value;

        _settings.Curve = Curves[Math.Max(0, _cboCurve.SelectedIndex)].Curve;
        _settings.AutoHome = _chkAutoHome.Checked;
        _settings.AutoHomeDelayMs = (int)(_numHomeDelay.Value * 1000);
        _settings.AutoHomeDurationMs = (int)(_numHomeDuration.Value * 1000);
        _settings.AutoHomeDuringHolds = _chkHomeDuringHolds.Checked;
        _settings.MotionWithoutScript = _chkMotionWithoutScript.Checked;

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

        _settings.Normalize();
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

    private void StopPreview() {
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

    protected override void OnFormClosed(FormClosedEventArgs e) {
        _deviceTimer.Stop();
        StopPreview();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) _deviceTimer.Dispose();
        base.Dispose(disposing);
    }

    private void EditMotion(AxisRange axis, string name, Label summary) {
        ScriptCurve curve = _cboCurve.SelectedIndex >= 0 ? Curves[_cboCurve.SelectedIndex].Curve : _settings.Curve;

        using var form = new MotionSettingsForm(axis.Motion, axis.Axis, name, curve, LearnPatternsAsync);
        if (form.ShowDialog(this) != DialogResult.OK) return;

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

    private static Button NewButton(string caption, Color background) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        BackColor = background,
        Margin = new Padding(6, 0, 0, 0),
        Padding = new Padding(6, 0, 6, 0)
    };
}
