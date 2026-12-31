using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// Edits one axis's motion generator, with a preview of what it does. Edits a copy, handed
/// back as <see cref="Result"/> on OK.
/// </summary>
public sealed class MotionSettingsForm : Form
{
    private static readonly (MotionKind Kind, string Caption)[] Kinds = [
        (MotionKind.None, "None"),
        (MotionKind.Pattern, "Pattern - a repeating wave"),
        (MotionKind.Random, "Random - smooth wandering"),
        (MotionKind.Curve, "Curve - one you draw, repeated"),
        (MotionKind.Script, "Script - a funscript of its own, looped"),
        (MotionKind.Learned, "Learned - moves from your own scripts")
    ];

    private static readonly (PatternShape Shape, string Caption)[] Shapes = [
        (PatternShape.Sine, "Sine"),
        (PatternShape.Triangle, "Triangle"),
        (PatternShape.Saw, "Saw"),
        (PatternShape.Square, "Square"),
        (PatternShape.DoubleBounce, "Double bounce"),
        (PatternShape.SharpBounce, "Sharp bounce")
    ];

    private readonly MotionSettings _settings;
    private readonly ScriptCurve _curve;

    private readonly ComboBox _cboKind = NewCombo(300);
    private readonly NumericUpDown _numMin = NewNumeric(0, 100, 0);
    private readonly NumericUpDown _numMax = NewNumeric(0, 100, 0);
    private readonly Label _lblPeriod = Caption("Cycle (seconds):");
    private readonly NumericUpDown _numPeriod = NewNumeric(MotionSettings.MinPeriodMs / 1000m, MotionSettings.MaxPeriodMs / 1000m, 1);
    private readonly ComboBox _cboShape = NewCombo(180);
    private readonly TextBox _txtScript = new() { Width = 420, BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 4, 6, 4) };
    private readonly NumericUpDown _numSpeed = NewNumeric(10, 400, 0);
    private readonly CheckBox _chkFillGaps = NewCheckBox("Also fill the script's gaps, and before it starts and after it ends");
    private readonly NumericUpDown _numMinGap = NewNumeric(1, 600, 1);
    private readonly MotionPreview _preview = new() { Dock = DockStyle.Fill, MinimumSize = new Size(0, 180) };
    private readonly Label _previewHint = new() { AutoSize = true, ForeColor = Theme.MutedText, Dock = DockStyle.Bottom, Padding = new Padding(0, 6, 0, 0) };

    private readonly List<Control> _patternRows = [];
    private readonly List<Control> _periodRows = [];
    private readonly List<Control> _scriptRows = [];

    private readonly List<Control> _learnedRows = [];
    private readonly Label _lblPatterns = new() { AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(0, 8, 6, 4) };
    private readonly Button _btnLearn = NewButton("Learn from My Scripts", Theme.SecondaryAction);

    private readonly string _axis;
    private readonly Func<IProgress<PatternLearningProgress>, CancellationToken, Task<MotionPatternLibrary>> _learn;
    private MotionPatternLibrary? _patterns;
    private CancellationTokenSource? _learning;
    private bool _loading = true;

    private IReadOnlyList<ActionPoint>? _previewScript;
    private string? _previewScriptPath;

    /// <param name="learn">Learns patterns from the user's scripts and saves them.</param>
    public MotionSettingsForm(MotionSettings settings, string axis, string axisName, ScriptCurve curve,
        Func<IProgress<PatternLearningProgress>, CancellationToken, Task<MotionPatternLibrary>> learn) {
        _settings = settings.Clone();
        _axis = axis;
        _curve = curve;
        _learn = learn;
        _patterns = MotionPatternLibrary.Load(MergeOptions.ResolvePath(MotionPatternLibrary.DefaultFileName));
        BuildUi(axisName);
        LoadControls();
    }

    /// <summary>The edited settings, once OK is pressed.</summary>
    public MotionSettings Result => _settings;

    private void BuildUi(string axisName) {
        Text = $"Motion - {axisName}";
        Size = new Size(820, 820);
        MinimumSize = new Size(640, 560);
        Icon = AppIcon.Window;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(15, 10, 20, 10) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _cboKind.DropDownStyle = ComboBoxStyle.DropDownList;
        _cboShape.DropDownStyle = ComboBoxStyle.DropDownList;

        AddRow(grid, Caption("Motion:"), _cboKind);
        AddRow(grid, Caption("Between:"), Row(_numMin, Caption("and"), _numMax));
        AddHint(grid, "Positions 0 to 100, before the axis's own range, rest, scale and invert are applied - as for its script.");
        _periodRows.AddRange(AddRow(grid, _lblPeriod, _numPeriod));
        _patternRows.AddRange(AddRow(grid, Caption("Shape:"), _cboShape));

        var browse = NewButton("Browse...", Theme.SecondaryAction);
        browse.Click += (_, _) => BrowseScript();
        _scriptRows.AddRange(AddRow(grid, Caption("Funscript:"), Row(_txtScript, browse)));
        _scriptRows.AddRange(AddRow(grid, Caption("Speed (%):"), _numSpeed));

        _btnLearn.Margin = new Padding(0, 4, 6, 4);
        _btnLearn.Click += async (_, _) => await LearnAsync();
        _learnedRows.AddRange(AddRow(grid, Caption("Patterns:"), _lblPatterns));
        _learnedRows.AddRange(AddRow(grid, new Label(), _btnLearn));

        AddRow(grid, new Label(), _chkFillGaps);
        AddRow(grid, Caption("Gaps of at least (s):"), _numMinGap);
        AddHint(grid, "Without this, the motion drives the axis only when the scene has no script for it. " +
            "A gap is a stretch of holding still, or a single move this long. The script gets the axis back just before the gap ends.");

        var previewPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(15, 0, 20, 10) };
        previewPanel.Controls.Add(_preview);
        previewPanel.Controls.Add(_previewHint);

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

        Controls.Add(previewPanel);
        Controls.Add(grid);
        Controls.Add(bar);

        var tips = new Tips();
        Disposed += (_, _) => tips.Dispose();
        tips.SetToolTip(_cboKind, "How the movement is made up: a repeating shape, a random wander, a curve you draw, a script on a loop, or patterns learned from your own scripts.");
        tips.SetToolTip(_numMin, "The lowest position the motion goes to.");
        tips.SetToolTip(_numMax, "The highest position the motion goes to.");
        tips.SetToolTip(_numPeriod, "Longer is slower.");
        tips.SetToolTip(_cboShape, "The shape of each cycle, drawn below.");
        tips.SetToolTip(_txtScript, "The funscript to play over and over. Only its main axis is used.");
        tips.SetToolTip(browse, "Chooses the funscript to loop.");
        tips.SetToolTip(_numSpeed, "How fast the looped script plays. 100 is as written.");
        tips.SetToolTip(_btnLearn, "Reads the multi-axis scripts in your library for how the other axes move with the stroke. Your scripts are not changed. It can be stopped.");
        tips.SetToolTip(_chkFillGaps, "Lets the motion take over whenever the script leaves this axis still for long enough.");
        tips.SetToolTip(_numMinGap, "How long the script must leave the axis still before the motion takes over, in seconds.");
        tips.CoverCaptions(grid);

        _cboKind.SelectedIndexChanged += (_, _) => UpdateView(kindChanged: true);
        _cboShape.SelectedIndexChanged += (_, _) => UpdateView();
        _numMin.ValueChanged += (_, _) => UpdateView();
        _numMax.ValueChanged += (_, _) => UpdateView();
        _numPeriod.ValueChanged += (_, _) => UpdateView();
        _numSpeed.ValueChanged += (_, _) => UpdateView();
        _txtScript.Leave += (_, _) => UpdateView();
        _chkFillGaps.CheckedChanged += (_, _) => _numMinGap.Enabled = _chkFillGaps.Checked;
        _preview.PointsChanged += (_, _) => UpdateView();
    }

    private void LoadControls() {
        foreach ((MotionKind _, string caption) in Kinds) _cboKind.Items.Add(caption);
        foreach ((PatternShape _, string caption) in Shapes) _cboShape.Items.Add(caption);

        _cboShape.SelectedIndex = Math.Max(0, Array.FindIndex(Shapes, entry => entry.Shape == _settings.Shape));
        _numMin.Value = _settings.Min;
        _numMax.Value = _settings.Max;
        _numPeriod.Value = Math.Clamp(_settings.PeriodMs / 1000m, _numPeriod.Minimum, _numPeriod.Maximum);
        _txtScript.Text = _settings.ScriptPath;
        _numSpeed.Value = Math.Clamp(_settings.SpeedPercent, 10, 400);
        _chkFillGaps.Checked = _settings.FillGaps;
        _numMinGap.Value = Math.Clamp(_settings.MinGapMs / 1000m, _numMinGap.Minimum, _numMinGap.Maximum);
        _numMinGap.Enabled = _settings.FillGaps;

        _cboKind.SelectedIndex = Math.Max(0, Array.FindIndex(Kinds, entry => entry.Kind == _settings.Kind));

        _loading = false;
        UpdateView(kindChanged: true);
    }

    /// <summary>Copies the controls into the settings, shows the rows that kind uses, and redraws the preview.</summary>
    private void UpdateView(bool kindChanged = false) {
        // Filling in one control must not save the others, still empty, over the settings.
        if (_loading) return;

        Save();
        MotionKind kind = _settings.Kind;

        if (kindChanged) {
            foreach (Control control in _patternRows) control.Visible = kind == MotionKind.Pattern;
            foreach (Control control in _periodRows) control.Visible = kind is MotionKind.Pattern or MotionKind.Random or MotionKind.Curve or MotionKind.Learned;
            foreach (Control control in _scriptRows) control.Visible = kind == MotionKind.Script;
            foreach (Control control in _learnedRows) control.Visible = kind == MotionKind.Learned;
            _lblPeriod.Text = kind switch {
                MotionKind.Random => "New position about every (s):",
                MotionKind.Learned => "Stroke if no script (s):",
                _ => "Cycle (seconds):"
            };
            if (kind == MotionKind.Learned && _learning is null) ShowPatternCount();
        }

        _preview.Points = kind == MotionKind.Curve ? _settings.Points : null;

        MotionGenerator? generator;

        if (kind == MotionKind.Curve) {
            // The points are drawn as entered, so the preview shows the curve before Min and Max squeeze it.
            MotionSettings shape = _settings.Clone();
            shape.Min = 0;
            shape.Max = 100;
            generator = MotionGenerator.Create(shape, 1, _curve);
            _preview.SpanMs = _settings.PeriodMs;
        } else {
            generator = kind == MotionKind.Learned
                ? MotionGenerator.CreateLearned(_settings, 1, _axis, _patterns)
                : MotionGenerator.Create(_settings, 1, _curve, kind == MotionKind.Script ? PreviewScript() : null);
            _preview.SpanMs = kind switch {
                MotionKind.Random => _settings.PeriodMs * 10.0,
                MotionKind.Learned => Math.Clamp(_settings.PeriodMs, StrokeClock.MinStrokeMs, StrokeClock.MaxStrokeMs) * 3.0 * MotionPhrase.Strokes,
                MotionKind.Script when _previewScript is { Count: > 0 } script => Math.Max(1000, (script[^1].At - script[0].At) * 100.0 / _settings.SpeedPercent * 1.5),
                _ => _settings.PeriodMs * 3.0
            };
        }

        _preview.Generator = generator;
        _preview.EmptyMessage = kind switch {
            MotionKind.None => "No motion: the axis follows its script only.",
            MotionKind.Script => "Choose a funscript with at least two keyframes to loop.",
            MotionKind.Learned => "Nothing learned for this axis yet.",
            _ => string.Empty
        };

        _previewHint.Text = kind switch {
            MotionKind.Curve => "One cycle. Drag a point to move it, click empty space to add one, right-click a point to remove it. Min and max then squeeze the curve into that part of the travel.",
            MotionKind.Random => "Ten periods of it. Each run of the player wanders differently.",
            MotionKind.Learned => "Three passages at a steady pace. With a stroke script, they keep time with its strokes instead, and are chosen to suit its speed and depth.",
            MotionKind.None => string.Empty,
            _ => "What the axis would do, before its range and shaping."
        };
    }

    private void ShowPatternCount() =>
        _lblPatterns.Text = _patterns is null
            ? "None yet. Learning reads every script in the player's folders and changes none of them."
            : $"{_patterns.CountFor(_axis):N0} for this axis, {_patterns.Phrases.Count:N0} in all, from {_patterns.Scenes:N0} multi-axis scenes.";

    /// <summary>Learns, or stops learning if it is under way. The patterns are shared by every axis.</summary>
    private async Task LearnAsync() {
        if (_learning is { } running) {
            running.Cancel();
            return;
        }

        using var learning = new CancellationTokenSource();
        _learning = learning;
        _btnLearn.Text = "Stop";
        _lblPatterns.Text = "Looking for scripts...";

        string? problem = null;

        try {
            var progress = new Progress<PatternLearningProgress>(now => {
                if (_learning == learning && !IsDisposed) _lblPatterns.Text = $"Reading scripts: {now.Done:N0} of {now.Total:N0} scenes...";
            });

            MotionPatternLibrary learned = await _learn(progress, learning.Token);
            if (learned.Phrases.Count > 0) _patterns = learned;
            else problem = "No multi-axis scripts to learn from were found in the player's folders.";
        } catch (OperationCanceledException) {
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            problem = $"Could not save the patterns: {ex.Message}";
        } finally {
            _learning = null;
        }

        if (IsDisposed) return;

        _btnLearn.Text = "Learn from My Scripts";
        ShowPatternCount();
        if (problem is not null) _lblPatterns.Text = problem;
        UpdateView();
    }

    protected override void OnFormClosed(FormClosedEventArgs e) {
        _learning?.Cancel();
        base.OnFormClosed(e);
    }

    /// <summary>The chosen loop script's keyframes, read again only when the path changes.</summary>
    private IReadOnlyList<ActionPoint>? PreviewScript() {
        string path = _settings.ScriptPath;
        if (string.Equals(path, _previewScriptPath, StringComparison.OrdinalIgnoreCase)) return _previewScript;

        _previewScriptPath = path;
        _previewScript = null;

        if (path.Length > 0 && File.Exists(path)) {
            try {
                Funscript script = Task.Run(() => ScriptReader.ReadAsync(path)).GetAwaiter().GetResult();
                _previewScript = [.. (script.Actions ?? []).OrderBy(action => action.At)];
            } catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) {
                _previewScript = null;
            }
        }

        return _previewScript;
    }

    private void BrowseScript() {
        using var dialog = new OpenFileDialog {
            Filter = "Funscripts (*.funscript)|*.funscript|All files (*.*)|*.*",
            Title = "Choose a funscript to loop"
        };

        if (_txtScript.Text.Length > 0 && Path.GetDirectoryName(_txtScript.Text) is { } folder && Directory.Exists(folder)) dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        _txtScript.Text = dialog.FileName;
        UpdateView();
    }

    private void Save() {
        _settings.Kind = Kinds[Math.Max(0, _cboKind.SelectedIndex)].Kind;
        _settings.Shape = Shapes[Math.Max(0, _cboShape.SelectedIndex)].Shape;
        _settings.Min = (int)Math.Min(_numMin.Value, _numMax.Value);
        _settings.Max = (int)Math.Max(_numMin.Value, _numMax.Value);
        _settings.PeriodMs = (int)(_numPeriod.Value * 1000);
        _settings.ScriptPath = _txtScript.Text.Trim();
        _settings.SpeedPercent = (int)_numSpeed.Value;
        _settings.FillGaps = _chkFillGaps.Checked;
        _settings.MinGapMs = (int)(_numMinGap.Value * 1000);

        // The point list is edited in place, so it is tidied without being swapped for a new one.
        if (_settings.Points.Count == 0) _settings.Points.AddRange(MotionSettings.DefaultPoints());
    }

    // --- Layout helpers ---

    private static Control[] AddRow(TableLayoutPanel grid, Control caption, Control input) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(caption, 0, row);
        grid.Controls.Add(input, 1, row);
        return [caption, input];
    }

    private static void AddHint(TableLayoutPanel grid, string text) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = Theme.MutedText, Margin = new Padding(0, 0, 0, 10) }, 1, row);
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(0, 8, 6, 0) };

    private static FlowLayoutPanel Row(params Control[] controls) {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static CheckBox NewCheckBox(string caption) => new() { Text = caption, AutoSize = true, Margin = new Padding(0, 6, 6, 6) };

    private static ComboBox NewCombo(int width) => new() {
        Width = width,
        FlatStyle = FlatStyle.Flat,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        Margin = new Padding(0, 4, 6, 4)
    };

    private static NumericUpDown NewNumeric(decimal minimum, decimal maximum, int decimals) => new() {
        Minimum = minimum,
        Maximum = maximum,
        DecimalPlaces = decimals,
        Increment = decimals > 0 ? 0.5m : 1,
        Width = 90,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 4)
    };

    private static Button NewButton(string caption, Color background) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        BackColor = background,
        Margin = new Padding(6, 0, 0, 0),
        Padding = new Padding(6, 0, 6, 0)
    };
}
