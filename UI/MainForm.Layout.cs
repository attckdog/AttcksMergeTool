using AttcksMergeTool.Models;

namespace AttcksMergeTool.UI;

/// <summary>
/// Control declarations and layout construction for <see cref="MainForm"/>. Kept in
/// its own partial file so the behaviour half stays readable; there is no designer.
/// </summary>
public sealed partial class MainForm
{
    // Top toolbar. The encoding switches used to live here; they are settings now, so they
    // sit in OptionsForm where they persist instead of resetting on every launch.
    private readonly TextBox _txtOutputName = new() { Text = MergeOptions.DefaultOutputName, Width = 200, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 0, 10, 0) };
    private readonly Button _btnStart = new ThemeButton { Text = "Start Merge", AutoSize = true };
    private readonly Button _btnMergeScript = new ThemeButton { Text = "Merge Funscript Only", AutoSize = true };
    private readonly Button _btnCancel = new ThemeButton { Text = "Cancel", AutoSize = true, Enabled = false };

    /// <summary>Shown once a job has written a merged funscript, and hidden again by the next job.</summary>
    private readonly Button _btnViewMerged = new ThemeButton { Text = "View Funscript", AutoSize = true, Visible = false };

    private readonly Button _btnRefresh = new ThemeButton { Text = "Refresh Files", AutoSize = true, Margin = new Padding(0, 0, 0, 5) };
    private readonly Button _btnOpenInput = new ThemeButton { Text = "Open Input Folder", AutoSize = true };
    private readonly Button _btnOpenOutput = new ThemeButton { Text = "Open Export Folder", AutoSize = true };
    private readonly Button _btnOptions = new ThemeButton { Text = "Options...", AutoSize = true };
    private readonly Button _btnTools = new ThemeButton { Text = "Tools...", AutoSize = true };
    private readonly Button _btnPlayer = new ThemeButton { Text = "Player...", AutoSize = true };

    /// <summary>
    /// Splits the log from the side panel. The side panel is the fixed half, so widening the
    /// window gives the extra room to the log rather than to a panel the user already sized.
    /// </summary>
    private readonly SplitContainer _split = new() {
        Dock = DockStyle.Fill,
        Orientation = Orientation.Vertical,
        FixedPanel = FixedPanel.Panel2,
        SplitterWidth = 6
    };

    /// <summary>
    /// Splits the left half into the script viewer above and the log below. The viewer is
    /// collapsed until a video is selected, and is the fixed half, so a taller window gives
    /// the extra room to the log.
    /// </summary>
    private readonly SplitContainer _logSplit = new() {
        Dock = DockStyle.Fill,
        Orientation = Orientation.Horizontal,
        FixedPanel = FixedPanel.Panel1,
        SplitterWidth = 6,
        Panel1Collapsed = true
    };

    /// <summary>The selected video's axes. It follows the selection, so it offers no Open button.</summary>
    private readonly ScriptViewerPanel _scriptViewer = new(allowBrowsing: false);

    // Side panel: video list, merge order and trim settings
    private readonly ListView _lstVideos = new DoubleBufferedListView {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        OwnerDraw = true,
        BorderStyle = BorderStyle.FixedSingle,
        ForeColor = Theme.Text
    };

    // Right-click menu on a video row. The toggle's text is set as the menu opens, to whichever
    // of Enable and Disable the row it was opened on needs.
    private readonly ContextMenuStrip _videoMenu = new() { ShowImageMargin = false };
    private readonly ToolStripMenuItem _mnuPreview = new("Preview");
    private readonly ToolStripMenuItem _mnuViewScript = new("View Script");
    private readonly ToolStripMenuItem _mnuCopyName = new("Copy Name");
    private readonly ToolStripMenuItem _mnuShowInFolder = new("Show in Folder");
    private readonly ToolStripMenuItem _mnuToggleEnabled = new("Disable");

    // Merge order. The list's order is the concat order, so these decide where each scene
    // lands in the merged video and its script.
    private readonly Button _btnMoveUp = new ThemeButton { Text = "Move Up" };
    private readonly Button _btnMoveDown = new ThemeButton { Text = "Move Down" };
    private readonly Button _btnShuffleOrder = new ThemeButton { Text = "Random" };
    private readonly Button _btnSortOrder = new ThemeButton { Text = "Alphabetical" };

    private readonly CheckBox _chkEnableTrim = new() { Text = "Enable Trimming", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly NumericUpDown _numStart = NewSectionNumeric(0, MaxTrimSeconds, 0, decimals: 3, increment: 1);
    private readonly NumericUpDown _numEnd = NewSectionNumeric(0, MaxTrimSeconds, 0, decimals: 3, increment: 1);

    // Injected audio. Edited like the trim: the controls show the selected video's settings,
    // and nothing reaches it until one of the Apply buttons is pressed.
    private readonly Label _lblVoiceSummary = new() { Dock = DockStyle.Top, Height = 28, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Button _btnChooseVoice = new ThemeButton { Text = "Choose Folders..." };
    private readonly Button _btnClearVoice = new ThemeButton { Text = "Clear" };
    private readonly NumericUpDown _numVoiceVolume = NewSectionNumeric(0, 400, VoiceInjection.DefaultVoiceVolumePercent, decimals: 0, increment: 10);
    private readonly NumericUpDown _numOriginalVolume = NewSectionNumeric(0, 200, VoiceInjection.DefaultOriginalVolumePercent, decimals: 0, increment: 10);
    private readonly NumericUpDown _numGapMin = NewSectionNumeric(0, 600, VoiceInjection.DefaultMinGapSeconds, decimals: 1, increment: 0.5M);
    private readonly NumericUpDown _numGapMax = NewSectionNumeric(0, 600, VoiceInjection.DefaultMaxGapSeconds, decimals: 1, increment: 0.5M);
    private readonly Button _btnApplyVoice = new ThemeButton { Text = "Apply to Selected" };
    private readonly Button _btnApplyVoiceAll = new ThemeButton { Text = "Apply to All" };

    // Output
    private readonly RichTextBox _txtLog = new() { Dock = DockStyle.Fill, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, ReadOnly = true, Font = Theme.LogFont };
    private readonly ProgressBar _progressBar = new() { Dock = DockStyle.Bottom, Height = 25, Style = ProgressBarStyle.Continuous, Visible = false };

    private readonly ToolTip _toolTip = new() {
        AutoPopDelay = 10000,
        InitialDelay = 500,
        ReshowDelay = 500,
        ShowAlways = true
    };

    /// <summary>
    /// The size the window opens at when there is nothing saved to restore. Twice what it
    /// used to be, so the log and the video list both start with room to read.
    /// </summary>
    private static readonly Size PreferredWindowSize = new(2000, 1300);

    /// <summary>24 hours, the practical ceiling for a trim timestamp.</summary>
    private const int MaxTrimSeconds = 86400;

    /// <summary>
    /// Narrowest the log half may be squeezed to. The log wraps at whatever width it is given,
    /// so this is about keeping it readable rather than about anything clipping.
    /// </summary>
    private const int MinLogWidth = 260;

    // The video list's columns, by index. Named because the row builder and the resize
    // handler both address them, and a bare 2 says nothing about which column it is.
    private const int NameColumn = 0;
    private const int LengthColumn = 1;
    private const int ScriptColumn = 2;
    private const int AxesColumn = 3;
    private const int AudioColumn = 4;
    private const int VoiceColumn = 5;

    /// <summary>Blank space at each edge of a cell, so its text does not touch its neighbour.</summary>
    private const int CellInset = 5;

    /// <summary>
    /// What a measured column adds to its widest string: the inset above at both edges, and
    /// enough slack that a header does not sit flush against the column that follows it.
    /// </summary>
    private const int CellPadding = (2 * CellInset) + 4;

    /// <summary>
    /// The measured columns together. Read back off the columns rather than tracked
    /// separately, so it cannot drift from what they were actually sized to.
    /// </summary>
    private int FixedColumnsWidth =>
        _lstVideos.Columns[LengthColumn].Width
        + _lstVideos.Columns[ScriptColumn].Width
        + _lstVideos.Columns[AxesColumn].Width
        + _lstVideos.Columns[AudioColumn].Width
        + _lstVideos.Columns[VoiceColumn].Width;

    private void BuildUi() {
        Text = "Attcks Funscript & Video Merger";
        Size = DefaultWindowSize();
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        _lstVideos.BackColor = Theme.Well;
        _txtLog.BackColor = Theme.Well;

        foreach (Control input in new Control[] { _txtOutputName, _numStart, _numEnd, _numVoiceVolume, _numOriginalVolume, _numGapMin, _numGapMax }) {
            input.BackColor = Theme.Field;
            input.ForeColor = Theme.Text;
        }

        _btnStart.BackColor = Theme.PrimaryAction;
        _btnCancel.BackColor = Theme.DestructiveAction;

        _btnStart.Click += async (_, _) => await RunJobAsync(scriptOnly: false);
        _btnMergeScript.Click += async (_, _) => await RunJobAsync(scriptOnly: true);
        _btnViewMerged.Click += BtnViewMerged_Click;
        _btnCancel.Click += BtnCancel_Click;
        _btnRefresh.Click += (_, _) => LoadInputFiles();
        _btnOpenInput.Click += (_, _) => OpenFolder(InputFolder, "Input folder");
        _btnOpenOutput.Click += (_, _) => OpenFolder(OutputFolder, "Export folder");
        _btnOptions.Click += BtnOptions_Click;
        _btnTools.Click += BtnTools_Click;
        _btnPlayer.Click += BtnPlayer_Click;

        BuildVideoColumns();
        BuildVideoMenu();
        _lstVideos.SelectedIndexChanged += LstVideos_SelectedIndexChanged;

        _btnMoveUp.Click += (_, _) => MoveSelectedVideo(-1);
        _btnMoveDown.Click += (_, _) => MoveSelectedVideo(1);
        _btnShuffleOrder.Click += BtnShuffleOrder_Click;
        _btnSortOrder.Click += BtnSortOrder_Click;

        ConfigureToolTips();

        // The splitter bar is the container's own background showing between the two panels.
        _split.BackColor = Theme.Toolbar;
        _split.Panel1.BackColor = Theme.Window;
        _split.Panel2.BackColor = Theme.SidePanel;

        // Dock order matters: fill first, then edges from innermost outward.
        _logSplit.BackColor = Theme.Toolbar;
        _logSplit.Panel1.BackColor = Theme.Window;
        _logSplit.Panel1.Padding = new Padding(8, 8, 8, 4);
        _logSplit.SplitterMoved += (_, _) => {
            if (!_logSplit.Panel1Collapsed && !_applyingViewerHeight) _settings.ScriptViewerHeight = _logSplit.SplitterDistance;
        };

        // The box has no inner margin of its own, so its text would touch the window's edge.
        var logHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Well, Padding = new Padding(LogicalToDeviceUnits(8), LogicalToDeviceUnits(6), 0, 0) };
        logHost.Controls.Add(_txtLog);

        _logSplit.Panel1.Controls.Add(_scriptViewer);
        _logSplit.Panel2.BackColor = Theme.Well;
        _logSplit.Panel2.Controls.Add(logHost);
        _logSplit.Panel2.Controls.Add(_progressBar);
        _split.Panel1.Controls.Add(_logSplit);
        _split.Panel2.Controls.Add(BuildSidePanel());

        Controls.Add(_split);
        Controls.Add(BuildTopPanel());

        // Only now that the container has been docked and has a real width. Both minimums are
        // validated against it, and a SplitContainer that has not been laid out yet is 150
        // pixels wide - narrower than the two together, which the setter rejects outright.
        _split.Panel1MinSize = MinLogWidth;
        _split.Panel2MinSize = Math.Max(AppSettings.MinSidePanelWidth, SidePanelContentWidth());
    }

    /// <summary>
    /// The narrowest side panel that shows every column of the list, with a readable part of the
    /// names, at the system's text size.
    /// </summary>
    private int SidePanelContentWidth() =>
        FixedColumnsWidth + MeasureCell("A short scene name") + SystemInformation.VerticalScrollBarWidth + 24;

    /// <summary>
    /// <see cref="PreferredWindowSize"/>, cut down to whatever the screen can actually show.
    /// The doubled height is taller than a 1080p desktop, and a window that opens off the
    /// bottom of the screen hides the controls along its edges.
    /// </summary>
    private static Size DefaultWindowSize() {
        Rectangle workingArea = Screen.PrimaryScreen?.WorkingArea
            ?? new Rectangle(Point.Empty, PreferredWindowSize);

        return new Size(
            Math.Min(PreferredWindowSize.Width, workingArea.Width),
            Math.Min(PreferredWindowSize.Height, workingArea.Height));
    }

    /// <summary>The toolbar: the merge itself, then the folders it reads and writes, then the other windows.</summary>
    private BarPanel BuildTopPanel() {
        var panel = new BarPanel(DockStyle.Top);

        panel.Controls.Add(new Label { Text = "Output Name:", AutoSize = true });
        panel.Controls.AddRange([_txtOutputName, _btnStart, _btnMergeScript, _btnCancel, _btnViewMerged]);
        panel.AddSeparator();
        panel.Controls.AddRange([_btnOpenInput, _btnOpenOutput]);
        panel.AddSeparator();
        panel.Controls.AddRange([_btnPlayer, _btnTools, _btnOptions]);

        return panel;
    }

    /// <summary>
    /// The side panel's contents. A grid rather than a stack of docked children: the panel is
    /// resizable now, and the list is the row that absorbs the change while the two groups
    /// below it keep the heights they were measured for.
    /// </summary>
    private TableLayoutPanel BuildSidePanel() {
        SectionBox orderGroup = BuildOrderGroup();
        SectionBox trimGroup = BuildTrimGroup();
        SectionBox voiceGroup = BuildVoiceGroup();

        var panel = new TableLayoutPanel {
            Dock = DockStyle.Fill,
            BackColor = Theme.SidePanel,
            Padding = new Padding(10),
            ColumnCount = 1,
            RowCount = 5
        };

        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        // The gap that used to be a spacer panel between the two groups. Set before the rows
        // are measured: a margin is taken out of the row it sits in, so a row sized to the
        // group alone would give the group back less than it was measured for and clip it.
        _lstVideos.Margin = new Padding(0);
        orderGroup.Margin = new Padding(0, 10, 0, 10);
        trimGroup.Margin = new Padding(0, 0, 0, 10);
        voiceGroup.Margin = new Padding(0);

        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, orderGroup.Height + orderGroup.Margin.Vertical));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, trimGroup.Height + trimGroup.Margin.Vertical));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, voiceGroup.Height + voiceGroup.Margin.Vertical));

        panel.Controls.Add(BuildListHeader(), 0, 0);
        panel.Controls.Add(_lstVideos, 0, 1);
        panel.Controls.Add(orderGroup, 0, 2);
        panel.Controls.Add(trimGroup, 0, 3);
        panel.Controls.Add(voiceGroup, 0, 4);

        return panel;
    }

    /// <summary>
    /// The video list's columns. The ones on the right are sized to their own contents, and
    /// the name column takes whatever is left - see <see cref="ResizeNameColumn"/>.
    /// </summary>
    /// <remarks>
    /// Measured rather than fixed, for the same reason the reorder buttons are: they are drawn
    /// in the system text size, and a width that fits a header at one size clips it at the next
    /// size up.
    /// </remarks>
    private void BuildVideoColumns() {
        _lstVideos.Columns.Add("Name", 150);
        AddMeasuredColumn("Length", TrimMarker + "0:00:00", HorizontalAlignment.Right);
        AddMeasuredColumn("Script", "Yes", HorizontalAlignment.Center);
        AddMeasuredColumn("Axes", "99", HorizontalAlignment.Right);
        AddMeasuredColumn("Audio", "Yes", HorizontalAlignment.Center);
        AddMeasuredColumn("Voice", "99", HorizontalAlignment.Center);

        // The header and the rows are drawn by hand: a Details ListView otherwise paints them
        // in the system colours, which read as a bright strip in this dark panel.
        _lstVideos.DrawColumnHeader += LstVideos_DrawColumnHeader;
        _lstVideos.DrawItem += LstVideos_DrawItem;

        _lstVideos.Resize += (_, _) => ResizeNameColumn();
    }

    /// <summary>
    /// Adds a column wide enough for both its header and the widest value it will ever hold.
    /// </summary>
    private void AddMeasuredColumn(string header, string widestValue, HorizontalAlignment alignment) =>
        _lstVideos.Columns.Add(
            header, Math.Max(MeasureCell(header), MeasureCell(widestValue)), alignment);

    private int MeasureCell(string text) =>
        TextRenderer.MeasureText(text, _lstVideos.Font).Width + CellPadding;

    /// <summary>
    /// Gives the name column whatever the measured columns leave over, so a wider side panel
    /// shows more of the filename rather than more empty space.
    /// </summary>
    private void ResizeNameColumn() {
        // Resize can arrive before the columns exist, while the list is being laid out.
        if (_lstVideos.Columns.Count <= VoiceColumn) return;

        // ClientSize already excludes the vertical scrollbar when the list is showing one, so
        // the couple of pixels taken off here are only the ones a rounded-up column would spill
        // over. Called again once the rows are in - see RefreshVideoList - because that is when
        // a scrollbar appears, and it narrows the client area without resizing the control.
        int available = _lstVideos.ClientSize.Width - FixedColumnsWidth - (2 * CellInset);

        _lstVideos.Columns[NameColumn].Width = Math.Max(60, available);
    }

    private void BuildVideoMenu() {
        Theme.StyleMenu(_videoMenu);

        _videoMenu.Items.AddRange([
            _mnuPreview, _mnuViewScript, _mnuCopyName, _mnuShowInFolder, new ToolStripSeparator(), _mnuToggleEnabled
        ]);

        _videoMenu.Opening += VideoMenu_Opening;
        _mnuPreview.Click += (_, _) => WithMenuVideo(PreviewVideo);
        _mnuViewScript.Click += (_, _) => WithMenuVideo(ViewScript);
        _mnuCopyName.Click += (_, _) => WithMenuVideo(CopyVideoName);
        _mnuShowInFolder.Click += (_, _) => WithMenuVideo(ShowVideoInFolder);
        _mnuToggleEnabled.Click += (_, _) => WithMenuVideo(ToggleVideoEnabled);

        _lstVideos.ContextMenuStrip = _videoMenu;
    }

    private void LstVideos_DrawColumnHeader(object? sender, DrawListViewColumnHeaderEventArgs e) =>
        Theme.DrawColumnHeader(e, e.Header?.Text ?? string.Empty, _lstVideos.Font, CellInset);

    private void LstVideos_DrawItem(object? sender, DrawListViewItemEventArgs e) {
        // A disabled row keeps its red when selected, as the fill rather than the text: red text
        // on the selection blue is unreadable, and white on blue would hide that it is disabled.
        bool disabled = e.Item.Tag is VideoSegmentSettings { Enabled: false };

        Theme.DrawRow(e, CellInset, disabled ? Theme.DestructiveAction : null);
    }

    /// <summary>The four reorder buttons, in the order they are laid out.</summary>
    private Button[] OrderButtons => [_btnMoveUp, _btnMoveDown, _btnShuffleOrder, _btnSortOrder];

    /// <summary>
    /// One row of a section, measured from the font rather than fixed: the window does not
    /// auto-scale, so a hardcoded height is only ever right at one system text size and clips
    /// the button captions outright at any larger one.
    /// </summary>
    private int SectionRowHeight => Font.Height + LogicalToDeviceUnits(14);

    /// <summary>
    /// A section laid out as rows of two caption-and-input pairs. A caption's column is as wide
    /// as its longest caption, and the two input columns share what is left.
    /// </summary>
    private (SectionBox Section, TableLayoutPanel Grid) NewSection(string title, int rows, Control? above = null) {
        var section = new SectionBox { Text = title, Dock = DockStyle.Fill };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = rows };

        for (int pair = 0; pair < 2; pair++) {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        }

        // Absolute, not percent: a percent row splits whatever the section turned out to be,
        // which hides a section that is too short instead of showing it.
        for (int row = 0; row < rows; row++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, SectionRowHeight));

        // Fill first, then what is docked above it.
        section.Controls.Add(grid);
        if (above is not null) section.Controls.Add(above);

        // This is what the side panel's row is sized from.
        section.Height = section.HeightFor((rows * SectionRowHeight) + (above?.Height ?? 0));

        return (section, grid);
    }

    private static void AddInputs(TableLayoutPanel grid, int row, string firstCaption, Control first, string secondCaption, Control second) {
        grid.Controls.Add(SectionCaption(firstCaption, left: 2), 0, row);
        grid.Controls.Add(first, 1, row);
        grid.Controls.Add(SectionCaption(secondCaption, left: 10), 2, row);
        grid.Controls.Add(second, 3, row);
    }

    /// <summary>Two buttons side by side, each half of the section's width.</summary>
    private static void AddButtons(TableLayoutPanel grid, int row, Button first, Button second) {
        var pair = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
        pair.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        foreach (Button button in new[] { first, second }) {
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(2);
            pair.Controls.Add(button);
        }

        grid.Controls.Add(pair, 0, row);
        grid.SetColumnSpan(pair, 4);
    }

    /// <summary>The reorder buttons, directly under the list they act on.</summary>
    private SectionBox BuildOrderGroup() {
        (SectionBox section, TableLayoutPanel grid) = NewSection("Merge Order", rows: 2);

        AddButtons(grid, 0, _btnMoveUp, _btnMoveDown);
        AddButtons(grid, 1, _btnShuffleOrder, _btnSortOrder);

        return section;
    }

    private SectionBox BuildTrimGroup() {
        (SectionBox section, TableLayoutPanel grid) = NewSection("Trim", rows: 3);

        var applyButton = new ThemeButton {
            Text = "Apply to Selected Video",
            Dock = DockStyle.Fill,
            Margin = new Padding(2),
            BackColor = Theme.PrimaryAction
        };
        applyButton.Click += BtnApplyTrim_Click;

        grid.Controls.Add(_chkEnableTrim, 0, 0);
        grid.SetColumnSpan(_chkEnableTrim, 4);
        AddInputs(grid, 1, "Start (sec):", _numStart, "End (sec):", _numEnd);
        grid.Controls.Add(applyButton, 0, 2);
        grid.SetColumnSpan(applyButton, 4);

        return section;
    }

    /// <summary>
    /// The injected-audio settings for the selected video: which library folders its voice
    /// clips come from, how loud they and the video's own audio play, and the silence between
    /// clips.
    /// </summary>
    private SectionBox BuildVoiceGroup() {
        _lblVoiceSummary.Height = Font.Height + LogicalToDeviceUnits(6);
        (SectionBox section, TableLayoutPanel grid) = NewSection("Injected Audio", rows: 4, above: _lblVoiceSummary);

        _btnApplyVoice.BackColor = Theme.PrimaryAction;

        _btnChooseVoice.Click += BtnChooseVoice_Click;
        _btnClearVoice.Click += BtnClearVoice_Click;
        _btnApplyVoice.Click += BtnApplyVoice_Click;
        _btnApplyVoiceAll.Click += BtnApplyVoiceAll_Click;

        AddButtons(grid, 0, _btnChooseVoice, _btnClearVoice);
        AddInputs(grid, 1, "Voice %:", _numVoiceVolume, "Original %:", _numOriginalVolume);
        AddInputs(grid, 2, "Gap min (s):", _numGapMin, "Gap max (s):", _numGapMax);
        AddButtons(grid, 3, _btnApplyVoice, _btnApplyVoiceAll);

        return section;
    }

    private static Label SectionCaption(string text, int left) => new() {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(left, 0, 4, 0)
    };

    /// <summary>A number field that fills its cell from side to side and sits in the middle of the row.</summary>
    private static NumericUpDown NewSectionNumeric(int minimum, int maximum, double value, int decimals, decimal increment) => new() {
        Minimum = minimum,
        Maximum = maximum,
        Value = (decimal)value,
        DecimalPlaces = decimals,
        Increment = increment,
        BorderStyle = BorderStyle.FixedSingle,
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        Margin = new Padding(2, 0, 2, 0)
    };

    private void ConfigureToolTips() {
        _toolTip.SetToolTip(_txtOutputName, "The base filename for the merged video and script. Do not include extensions or axis names");

        _toolTip.SetToolTip(_btnMergeScript, "Merges just the funscripts, in the same order and with the same trims, without encoding any video.");
        _toolTip.SetToolTip(_btnViewMerged, "Opens the merged funscript in the script viewer.");
        _toolTip.SetToolTip(_btnCancel, "Stops the running job. The current ffmpeg step is killed and the intermediate files are cleared.");
        _toolTip.SetToolTip(_btnOpenInput, "Opens the folder that is scanned for source videos and funscripts in Explorer.");
        _toolTip.SetToolTip(_btnOpenOutput, "Opens the folder the merged video and funscript are written to in Explorer.");
        _toolTip.SetToolTip(_btnOptions, "Folders, ffmpeg and ffprobe paths, encoding quality and everything else that is remembered between launches.");
        _toolTip.SetToolTip(_btnTools, "Helpers for organising files, such as sorting a folder of videos by whether they have a multi-axis funscript.");
        _toolTip.SetToolTip(_btnPlayer, "Plays videos from your folders with their funscripts, and drives a connected TCode device such as the SR6 in time with them.");

        _toolTip.SetToolTip(_lstVideos, "The merge order, top to bottom. Select a video here to reorder it or configure its trim settings; right-click it to preview or disable it. Drag the divider on the left to resize this panel.");

        _toolTip.SetToolTip(_btnMoveUp, "Moves the selected video one place earlier in the merge, taking its funscripts with it.");
        _toolTip.SetToolTip(_btnMoveDown, "Moves the selected video one place later in the merge, taking its funscripts with it.");
        _toolTip.SetToolTip(_btnShuffleOrder, "Shuffles the videos into a random merge order.");
        _toolTip.SetToolTip(_btnSortOrder, "Sorts the videos by filename - the order they are listed in after a refresh.");
        _toolTip.SetToolTip(_chkEnableTrim, "Check this to trim the currently selected video in the list.");
        _toolTip.SetToolTip(_numStart, "The timestamp in seconds where the video segment should start.");
        _toolTip.SetToolTip(_numEnd, "The timestamp in seconds where the video segment should end. Set to 0 to keep the rest of the video.");

        _toolTip.SetToolTip(_btnChooseVoice, "Picks the folders of the audio library that random voice clips are drawn from for this video. A folder includes everything below it.");
        _toolTip.SetToolTip(_btnClearVoice, "Removes every folder, so this video keeps its own audio untouched once applied.");
        _toolTip.SetToolTip(_numVoiceVolume, "How loud the injected clips play, as a percentage of their own level.");
        _toolTip.SetToolTip(_numOriginalVolume, "How loud the video's own audio plays underneath the injected clips. Lower it to let the voices stand out.");
        _toolTip.SetToolTip(_numGapMin, "The shortest silence between two injected clips, in seconds.");
        _toolTip.SetToolTip(_numGapMax, "The longest silence between two injected clips, in seconds. Each gap is a random length between the two.");
        _toolTip.SetToolTip(_btnApplyVoice, "Saves these injected audio settings to the selected video.");
        _toolTip.SetToolTip(_btnApplyVoiceAll, "Saves these injected audio settings to every video in the list.");
    }
}
