using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>The pages of <see cref="SettingsForm"/>, in the order they are listed.</summary>
public enum SettingsPage
{
    Library,
    Device,
    Axes,
    Motion,
    Merge,
    Encoding,
    Paths,
    AudioSorting,
    Application,
    Help,
    About
}

/// <summary>
/// Control declarations and layout construction for <see cref="SettingsForm"/>. Split from
/// the behaviour half the same way <see cref="MainForm"/> is, and for the same reason.
/// </summary>
public sealed partial class SettingsForm
{
    /// <summary>Width of the caption column, sized for the longest label on any page.</summary>
    internal const int CaptionWidth = 215;

    /// <summary>
    /// Width of the input column. Fixed rather than proportional: the grid auto-sizes to fit
    /// its rows, and a percentage column inside an auto-sizing table collapses to whatever its
    /// widest control asked for, which is not the same number on every page.
    /// </summary>
    private const int InputWidth = 560;

    private const string RepositoryUrl = "https://github.com/attckdog/AttcksMergeTool";
    private const string LicenseUrl = "https://www.gnu.org/licenses/gpl-3.0.html";

    /// <summary>The LogicalName the project file gives the embedded LICENSE.</summary>
    private const string LicenseResourceName = "AttcksMergeTool.LICENSE";

    private readonly NavList _categories = new();

    /// <summary>Holds every page; exactly one is visible at a time.</summary>
    private readonly Panel _pageHost = new() { Dock = DockStyle.Fill, Padding = new Padding(15, 5, 5, 5) };

    /// <param name="Reset">Puts the page's settings back to their defaults, or null when it has none or cannot be changed now.</param>
    private sealed record PageEntry(string Caption, Panel Panel, Action? Reset);

    private readonly List<PageEntry> _pages = [];

    // --- Paths and tools ---

    private readonly TextBox _txtTempFolder = NewTextBox();
    private readonly TextBox _txtOutputFolder = NewTextBox();
    private readonly TextBox _txtConcatListFile = NewTextBox();
    private readonly TextBox _txtChapterMetadataFile = NewTextBox();
    private readonly TextBox _txtAudioFolder = NewTextBox();
    private readonly TextBox _txtFfmpegPath = NewTextBox();
    private readonly TextBox _txtFfprobePath = NewTextBox();

    private readonly CheckBox _chkIncludeSubfolders = NewCheckBox("Include subfolders of the input folder");

    /// <summary>Where the result of a "Test" click is reported, instead of a message box.</summary>
    /// <remarks>
    /// A row in the grid rather than a docked strip: the page scrolls, and a bottom-docked
    /// child of a scrolling panel stays pinned to the viewport instead of to the content.
    /// </remarks>
    private readonly Label _lblToolStatus = new() {
        AutoSize = true,
        ForeColor = Theme.MutedText,
        Margin = new Padding(0, 4, 0, 4)
    };

    // --- Encoding ---

    private readonly CheckBox _chkNvenc = NewCheckBox("Use NVENC hardware encoding");
    private readonly CheckBox _chkAv1 = NewCheckBox("Use AV1 (smaller files; H.264 is more compatible)");
    private readonly TextBox _txtTargetResolution = NewTextBox();
    private readonly NumericUpDown _numTargetFps = NewNumeric(1, 240);
    private readonly NumericUpDown _numParallelEncodes = NewNumeric(1, 16);
    private readonly NumericUpDown _numAv1Quality = NewNumeric(0, 63);
    private readonly NumericUpDown _numH264Quality = NewNumeric(0, 63);
    private readonly ComboBox _cboNvencPreset = NewCombo(["p1", "p2", "p3", "p4", "p5", "p6", "p7"]);
    private readonly ComboBox _cboAv1Preset = NewCombo([.. Enumerable.Range(0, 14).Select(n => n.ToString())]);
    private readonly ComboBox _cboX264Preset = NewCombo([
        "ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow"
    ]);
    private readonly TextBox _txtAudioBitrate = NewTextBox();
    private readonly NumericUpDown _numAudioChannels = NewNumeric(1, 8);
    private readonly NumericUpDown _numAudioSampleRate = NewNumeric(8000, 192000, increment: 1000);

    // --- Merge and script ---

    private readonly TextBox _txtOutputName = NewTextBox();
    private readonly NumericUpDown _numMaxAxisSpeed = NewNumeric(10, 1000, increment: 10);
    private readonly TextBox _txtVideoExtensions = NewTextBox();

    private readonly CheckBox _chkTransitionGaps = NewCheckBox("Add black frames between scenes");
    private readonly CheckBox _chkSkipUnscripted = NewCheckBox("Skip videos with no funscript");
    private readonly CheckBox _chkCreditsSlides = NewCheckBox("End the video with credits slides");

    // --- Application ---

    private readonly CheckBox _chkRememberBounds = NewCheckBox("Remember window size and position");
    private readonly CheckBox _chkRefreshOnLaunch = NewCheckBox("Scan the input folder on launch");
    private readonly CheckBox _chkWarnOverwrite = NewCheckBox("Warn before overwriting an existing output");
    private readonly NumericUpDown _numLogFontSize = NewNumeric(6, 24);

    // --- Audio sorting ---

    private readonly TextBox _txtSortSource = NewTextBox();
    private readonly TextBox _txtSortDestination = NewTextBox();
    private readonly Button _btnSortPreview = NewSmallButton("Preview");
    private readonly Button _btnSortRun = NewButton("Sort Pack", Theme.PrimaryAction);

    private readonly Label _lblSortStatus = new() {
        AutoSize = true,
        ForeColor = Theme.MutedText,
        Margin = new Padding(0, 4, 0, 4)
    };

    /// <summary>The plan or result, folder by folder. Fixed height, since it can run to a hundred lines.</summary>
    private readonly TextBox _txtSortSummary = new() {
        Multiline = true,
        ReadOnly = true,
        WordWrap = false,
        ScrollBars = ScrollBars.Both,
        Height = 260,
        Dock = DockStyle.Fill,
        Font = Theme.LogFont,
        BackColor = Theme.Well,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 4)
    };

    // --- Buttons ---

    private readonly Button _btnOk = NewButton("OK", Theme.PrimaryAction);
    private readonly Button _btnCancel = NewButton("Cancel", Theme.SecondaryAction);
    private readonly Button _btnDefaults = NewButton("Restore Page Defaults", Theme.SecondaryAction);

    private readonly Tips _toolTip = new();

    private void BuildUi() {
        Text = "Settings";
        // Wide enough for a row of the Axes page, so that it never needs to scroll sideways.
        Rectangle screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(Math.Min(1460, screen.Width), Math.Min(860, screen.Height));
        MinimumSize = new Size(Math.Min(900, screen.Width), 500);
        Icon = AppIcon.Window;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        _categories.SelectedIndexChanged += Categories_SelectedIndexChanged;

        _btnOk.Click += BtnOk_Click;
        _btnDefaults.Click += BtnDefaults_Click;
        _btnCancel.DialogResult = DialogResult.Cancel;

        AcceptButton = _btnOk;
        CancelButton = _btnCancel;

        var defaults = new AppSettings();

        // In the order of SettingsPage.
        foreach ((string caption, Panel page, Action reset) in _player.Pages) AddPage(caption, page, reset);
        AddMergingPage("Merge", BuildMergePage(), () => LoadMerge(defaults));
        AddMergingPage("Encoding", BuildEncodingPage(), () => LoadEncoding(defaults));
        AddMergingPage("Paths & Tools", BuildPathsPage(), () => LoadPaths(defaults));
        AddMergingPage("Audio Sorting", BuildAudioSortingPage(), null);
        AddMergingPage("Application", BuildApplicationPage(), () => LoadApplication(defaults));
        AddTextPage("Help", FillHelpPage);
        AddTextPage("About", FillAboutPage);

        ConfigureToolTips();

        // Dock order matters: fill first, then edges from innermost outward.
        Controls.Add(_pageHost);
        Controls.Add(BuildButtonBar());
        Controls.Add(BuildCategoryRail());
    }

    private Panel BuildCategoryRail() {
        var rail = new Panel {
            Dock = DockStyle.Left,
            Width = _categories.FittedWidth + 20,
            BackColor = Theme.SidePanel,
            Padding = new Padding(10)
        };

        rail.Controls.Add(_categories);

        return rail;
    }

    private BarPanel BuildButtonBar() {
        var bar = new BarPanel(DockStyle.Bottom);

        // Right-to-left flow, so the first added button is the rightmost one.
        bar.Controls.Add(_btnOk);
        bar.Controls.Add(_btnCancel);
        bar.Controls.Add(_btnDefaults);

        return bar;
    }

    /// <summary>Registers a page a running tool works from, which is only shown while one runs.</summary>
    private void AddMergingPage(string caption, Panel page, Action? reset) {
        if (!_mergingEditable) {
            foreach (Control control in page.Controls) control.Enabled = false;
            page.Controls.Add(new Label {
                Text = "A tool is still working. These can be changed when it has finished.",
                Dock = DockStyle.Top,
                AutoSize = true,
                ForeColor = Theme.ForLogLevel(LogLevel.Warning),
                Padding = new Padding(0, 4, 0, 12)
            });
        }

        AddPage(caption, page, _mergingEditable ? reset : null);
    }

    /// <summary>
    /// Registers a page of text, which is made only when it is first shown: with some hundred
    /// labels each, these would hold up the opening of the window.
    /// </summary>
    private void AddTextPage(string caption, Action<Panel, TableLayoutPanel> fill) {
        Panel page = NewPage();

        page.VisibleChanged += (_, _) => {
            if (!page.Visible || page.Controls.Count > 0) return;

            // Laid out once at the end, not for every line.
            TableLayoutPanel stack = NewStack();
            stack.SuspendLayout();
            fill(page, stack);

            // Measured here once; the table would measure each line again and again as it settles.
            foreach (Label line in stack.Controls.OfType<Label>()) {
                Size size = line.GetPreferredSize(line.MaximumSize);
                line.AutoSize = false;
                line.Size = size;
            }

            stack.ResumeLayout(false);
            page.Controls.Add(stack);
        };

        AddPage(caption, page, null);
    }

    /// <summary>Registers one page and its rail entry.</summary>
    private void AddPage(string caption, Panel page, Action? reset) {
        page.Dock = DockStyle.Fill;
        page.Visible = false;

        _pages.Add(new PageEntry(caption, page, reset));
        _pageHost.Controls.Add(page);
        _categories.Items.Add(caption);
    }

    private Panel BuildPathsPage() {
        Panel page = NewPage();
        TableLayoutPanel grid = NewGrid();

        AddCheckRow(grid, _chkIncludeSubfolders);
        AddHint(grid,
            "Scans every folder beneath the input folder as well. Scenes are still matched by "
            + "filename rather than by folder, and a name found in two folders is reported in "
            + "the log. The temp and output folders are left out of the scan.");

        AddRow(grid, "Temp folder:", _txtTempFolder, BrowseFolderButton(_txtTempFolder));
        AddRow(grid, "Output folder:", _txtOutputFolder, BrowseFolderButton(_txtOutputFolder));
        AddHint(grid, "Leave the output folder blank to write beside the application.");

        AddRow(grid, "Audio library folder:", _txtAudioFolder, BrowseFolderButton(_txtAudioFolder));
        AddHint(grid,
            "Voice packs dropped in here can be mixed into any video's audio. Every folder "
            + "beneath it can be picked from, so packs can keep their own layout.");

        AddRow(grid, "Concat list file:", _txtConcatListFile);
        AddRow(grid, "Chapter metadata file:", _txtChapterMetadataFile);
        AddHint(grid, "Scratch files. Relative names are resolved against the application folder.");

        AddRow(grid, "ffmpeg:", _txtFfmpegPath, Trailing(
            BrowseExecutableButton(_txtFfmpegPath), TestToolButton(_txtFfmpegPath)));
        AddRow(grid, "ffprobe:", _txtFfprobePath, Trailing(
            BrowseExecutableButton(_txtFfprobePath), TestToolButton(_txtFfprobePath)));
        AddHint(grid, "A bare name such as \"ffmpeg\" is looked up on PATH.");
        AddFullWidthRow(grid, _lblToolStatus);

        page.Controls.Add(grid);

        return page;
    }

    private Panel BuildEncodingPage() {
        Panel page = NewPage();
        TableLayoutPanel grid = NewGrid();

        AddCheckRow(grid, _chkNvenc);
        AddCheckRow(grid, _chkAv1);

        AddRow(grid, "Target resolution:", _txtTargetResolution);
        AddRow(grid, "Target frame rate:", _numTargetFps);
        AddRow(grid, "Parallel encodes:", _numParallelEncodes);

        AddRow(grid, "AV1 quality (CQ/CRF):", _numAv1Quality);
        AddRow(grid, "H.264 quality (CQ/CRF):", _numH264Quality);
        AddHint(grid, "Lower is better quality and a larger file. AV1 defaults to 30, H.264 to 23.");

        AddRow(grid, "NVENC preset:", _cboNvencPreset);
        AddRow(grid, "libsvtav1 preset:", _cboAv1Preset);
        AddRow(grid, "libx264 preset:", _cboX264Preset);
        AddHint(grid, "Only the preset for the encoder the options above select is used.");

        AddRow(grid, "Audio bitrate:", _txtAudioBitrate);
        AddRow(grid, "Audio channels:", _numAudioChannels);
        AddRow(grid, "Audio sample rate:", _numAudioSampleRate);

        page.Controls.Add(grid);

        return page;
    }

    private Panel BuildMergePage() {
        Panel page = NewPage();
        TableLayoutPanel grid = NewGrid();

        AddRow(grid, "Default output name:", _txtOutputName);
        AddHint(grid, "What the main window starts with. No extension and no axis name.");

        AddCheckRow(grid, _chkTransitionGaps);
        AddHint(grid,
            "Each scene is preceded by black, long enough for every axis to reach the position "
            + "the next scene opens at. Without it the device is asked to get there instantly.");

        AddRow(grid, "Max axis speed (units/sec):", _numMaxAxisSpeed);
        AddHint(grid,
            "How fast an axis may travel across a seam, in position units per second. Lower is "
            + "gentler and makes the black longer; at 100 a full-range move takes one second.");

        AddCheckRow(grid, _chkSkipUnscripted);
        AddHint(grid,
            "A video with no funscript of the same name is left out of the merge. Uncheck to "
            + "merge it anyway, where it plays as an unscripted stretch of the timeline.");

        AddCheckRow(grid, _chkCreditsSlides);
        AddHint(grid,
            $"Credits each scene at the end of the video: the creator and performers its funscripts "
            + $"name, and the performers of any voice clips injected into it. {CreditSlides.ScenesPerSlide} "
            + $"scenes to a slide, {CreditSlides.SlideDurationMs / 1000.0:0.#} seconds each.");

        AddRow(grid, "Video extensions:", _txtVideoExtensions);
        AddHint(grid, "Comma separated. These decide what the input folder scan treats as a video.");

        page.Controls.Add(grid);

        return page;
    }

    private Panel BuildApplicationPage() {
        Panel page = NewPage();
        TableLayoutPanel grid = NewGrid();

        AddCheckRow(grid, _chkRememberBounds);
        AddCheckRow(grid, _chkRefreshOnLaunch);
        AddCheckRow(grid, _chkWarnOverwrite);
        AddRow(grid, "Log font size:", _numLogFontSize);

        page.Controls.Add(grid);

        return page;
    }

    /// <summary>A tool rather than settings: nothing on this page is saved by OK.</summary>
    private Panel BuildAudioSortingPage() {
        Panel page = NewPage();
        TableLayoutPanel grid = NewGrid();

        _btnSortPreview.Click += async (_, _) => await SortAudioAsync(apply: false);
        _btnSortRun.Click += async (_, _) => await SortAudioAsync(apply: true);
        _btnSortRun.Margin = new Padding(0, 4, 4, 4);

        AddFullWidthRow(grid, NewMutedLabel(
            "Sorts a voice pack into Voice / Category / Intensity folders, such as "
            + "Female\\Moaning\\3-High, by reading its folder and file names. Tuned for the "
            + "OpenNSFW VA pack."));

        AddRow(grid, "Pack to sort:", _txtSortSource, BrowseFolderButton(_txtSortSource));
        AddRow(grid, "Sorted folder:", _txtSortDestination, BrowseFolderButton(_txtSortDestination));
        AddHint(grid,
            "The pack itself is not changed. The sorted folder holds hard links to its clips, so "
            + "they take no extra space; on another drive they are copied instead. Raw takes that "
            + "have a processed version, and exact duplicates, are left out. Sorting again only "
            + "adds clips that aren't there yet.");

        AddRow(grid, string.Empty, Trailing(_btnSortRun, _btnSortPreview));
        AddFullWidthRow(grid, _lblSortStatus);
        AddRow(grid, "Result:", _txtSortSummary);

        page.Controls.Add(grid);

        return page;
    }

    private static TableLayoutPanel NewStack() {
        var stack = new TableLayoutPanel {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(0, 0, 20, 0)
        };

        stack.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        return stack;
    }

    private void FillHelpPage(Panel page, TableLayoutPanel stack) {
        // Links to each topic, as the page is long.
        var index = new FlowLayoutPanel {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MaximumSize = new Size(CaptionWidth + InputWidth, 0),
            Margin = new Padding(0, 0, 0, 4)
        };
        AddStackRow(stack, index);

        void AddTopic(string title) {
            Label heading = NewHeading(title);
            LinkLabel link = NewLinkLabel(title);
            link.Margin = new Padding(0, 4, 18, 2);
            link.LinkClicked += (_, _) => page.AutoScrollPosition = new Point(0, heading.Top);
            index.Controls.Add(link);
            AddStackRow(stack, heading);
        }

        foreach ((string title, string[] lines) in HelpTopics.All) {
            AddTopic(title);

            foreach (string line in lines) {
                bool bullet = line.StartsWith("- ", StringComparison.Ordinal);
                Label text = NewMutedLabel(bullet ? line[2..] : line);

                if (!bullet) {
                    AddStackRow(stack, text);
                    continue;
                }

                // The bullet is drawn in the space left for it, so that a second line starts under the first.
                text.Padding = new Padding(20, 0, 0, 0);
                text.Paint += (_, e) => TextRenderer.DrawText(e.Graphics, "\u2022", text.Font, Point.Empty, text.ForeColor);
                AddStackRow(stack, text);
            }
        }

        AddTopic("Keys");
        AddStackRow(stack, NewMutedLabel("These work in the player."));
        AddStackRow(stack, new Label {
            Text = PlayerHotkeys.Help(),
            UseMnemonic = false,
            AutoSize = true,
            MaximumSize = new Size(CaptionWidth + InputWidth, 0),
            Font = Theme.LogFont,
            ForeColor = Theme.MutedText,
            Margin = new Padding(0, 4, 0, 4)
        });

        AddTopic("More help");
        AddStackRow(stack, NewLink("Read the full guide", RepositoryUrl + "#readme"));
        AddStackRow(stack, NewLink("Report a problem or ask for something", RepositoryUrl + "/issues"));
    }

    /// <summary>
    /// A single column rather than the caption/input grid, since nothing here is a setting.
    /// The license is laid out at its full height so the page has one scrollbar, not a
    /// scrolling text box nested inside a scrolling page.
    /// </summary>
    private void FillAboutPage(Panel page, TableLayoutPanel stack) {
        AddStackRow(stack, new PictureBox {
            Image = AppIcon.Logo,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = LogicalToDeviceUnits(new Size(96, 96)),
            Margin = new Padding(0, 4, 0, 8)
        });
        AddStackRow(stack, new Label {
            Text = "Attck's Funscript & Video Merger",
            UseMnemonic = false,
            AutoSize = true,
            Font = new Font(Font.FontFamily, 13F, FontStyle.Bold),
            Margin = new Padding(0, 4, 0, 0)
        });
        AddStackRow(stack, NewMutedLabel($"Version {DisplayVersion()}"));
        AddStackRow(stack, NewMutedLabel("Plays videos with their funscripts, drives a TCode device such as the SR6 in time with them, "
            + "and joins videos and scripts into one."));
        AddStackRow(stack, NewLink("Created by attckdog", RepositoryUrl));
        AddStackRow(stack, NewLink("See what is new, and get the latest version", RepositoryUrl + "/releases"));
        AddStackRow(stack, NewLink("Report a problem", RepositoryUrl + "/issues"));

        AddStackRow(stack, NewHeading("Your Files"));
        AddStackRow(stack, NewMutedLabel("What the app keeps. Everything stays on this computer."));
        AddStackRow(stack, NewLink("Settings, playlists and tags, and crash.log", Path.GetDirectoryName(SettingsStore.Default.FilePath)!));
        AddStackRow(stack, NewLink("History of Bulk Operations", OperationHistory.DefaultRoot));
        AddStackRow(stack, NewLink("Library pictures and previews", ThumbnailStore.DefaultFolder));

        AddStackRow(stack, NewHeading("Credits"));
        AddCredit(stack, "FFmpeg", "https://ffmpeg.org/",
            "ffmpeg and ffprobe do all of the encoding, joining and measuring. Not bundled: they "
            + "are installed separately and licensed by the FFmpeg developers under the LGPL "
            + "or GPL, depending on the build.");
        AddCredit(stack, "VLC", "https://www.videolan.org/",
            "libVLC and LibVLCSharp play the videos in the player. By VideoLAN, under the LGPL 2.1 or later.");
        AddCredit(stack, ".NET and Windows Forms", "https://dotnet.microsoft.com/",
            "The runtime and UI framework, by Microsoft and the .NET Foundation, under the MIT License.");

        AddStackRow(stack, NewHeading("Voice Pack"));
        AddCredit(stack, $"{VoicePackCredits.PackName}: @{VoicePackCredits.PackHandle}", VoicePackCredits.PackUrl,
            "Voice clips for injected audio come from the OpenNSFW Voice Pack, used under the Creative "
            + "Commons Attribution 4.0 International License. Thank you to every performer below. The "
            + "clips must not be used to train AI or to imitate a performer's voice.");
        AddStackRow(stack, NewLink("Download the pack: opennsfw.carrd.co", VoicePackCredits.PackSiteUrl));
        AddStackRow(stack, NewLink("Creative Commons Attribution 4.0", VoicePackCredits.PackLicenseUrl));
        AddCreditGroup(stack, "Female VA Pack", VoicePackCredits.Female);
        AddCreditGroup(stack, "Male VA Pack", VoicePackCredits.Male);
        AddCreditGroup(stack, "Sound editing (Hoshinomeririri pack)", VoicePackCredits.Editors);

        AddStackRow(stack, NewHeading("License"));
        AddStackRow(stack, NewMutedLabel(
            "Copyright (C) 2025 attckdog. This program is free software: you can redistribute it "
            + "and/or modify it under the terms of the GNU General Public License as published by "
            + "the Free Software Foundation, either version 3 of the License, or (at your option) "
            + "any later version. It is distributed in the hope that it will be useful, but "
            + "WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or "
            + "FITNESS FOR A PARTICULAR PURPOSE."));
        AddStackRow(stack, NewLink("GNU General Public License v3.0", LicenseUrl));

        string license = ReadLicenseText();

        // Sized to the text rather than docked, so it never scrolls by itself. The text is
        // hard-wrapped already, so turning word wrap off keeps the measured size exact.
        Size textSize = TextRenderer.MeasureText(license, Theme.LogFont);

        AddStackRow(stack, new TextBox {
            Text = license,
            Multiline = true,
            ReadOnly = true,
            WordWrap = false,
            ScrollBars = ScrollBars.None,
            Size = new Size(textSize.Width + 12, textSize.Height + 12),
            Anchor = AnchorStyles.Left,
            Font = Theme.LogFont,
            // Set explicitly: a read-only TextBox otherwise falls back to the light system grey.
            BackColor = Theme.Well,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 8, 0, 4)
        });
    }

    private void AddCredit(TableLayoutPanel stack, string name, string url, string description) {
        AddStackRow(stack, NewLink(name, url));
        AddStackRow(stack, NewMutedLabel(description));
    }

    /// <summary>A caption over the handles as links, flowed side by side to keep the page short.</summary>
    private void AddCreditGroup(TableLayoutPanel stack, string caption, IReadOnlyList<VoiceCredit> credits) {
        AddStackRow(stack, NewMutedLabel(caption));

        var flow = new FlowLayoutPanel {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MaximumSize = new Size(CaptionWidth + InputWidth, 0),
            Margin = new Padding(0, 0, 0, 4)
        };

        foreach (VoiceCredit credit in credits) {
            LinkLabel link = NewLink(credit.Display, credit.Url);
            link.Margin = new Padding(0, 2, 14, 2);
            flow.Controls.Add(link);
        }

        AddStackRow(stack, flow);
    }

    private static void AddStackRow(TableLayoutPanel stack, Control control) {
        int row = stack.RowCount++;
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(control, 0, row);
    }

    private Label NewHeading(string text) => new() {
        Text = text,
        AutoSize = true,
        Font = new Font(Font, FontStyle.Bold),
        Margin = new Padding(0, 16, 0, 2)
    };

    private static Label NewMutedLabel(string text) => new() {
        Text = text,
        UseMnemonic = false,
        AutoSize = true,
        // As wide as a settings page's caption and input, so the text wraps to the same measure.
        MaximumSize = new Size(CaptionWidth + InputWidth, 0),
        ForeColor = Theme.MutedText,
        Margin = new Padding(0, 2, 0, 4)
    };

    /// <param name="url">A web page, or a folder.</param>
    private LinkLabel NewLink(string text, string url) {
        LinkLabel link = NewLinkLabel(text);
        link.LinkClicked += (_, _) => OpenLink(url);
        _toolTip.SetToolTip(link, url);

        return link;
    }

    private static LinkLabel NewLinkLabel(string text) => new() {
        Text = text,
        UseMnemonic = false,
        AutoSize = true,
        LinkColor = Theme.Link,
        VisitedLinkColor = Theme.Link,
        ActiveLinkColor = Theme.Text,
        LinkBehavior = LinkBehavior.HoverUnderline,
        Margin = new Padding(0, 6, 0, 0)
    };

    // --- Row and control construction ---

    private static Panel NewPage() => new() { AutoScroll = true };

    /// <summary>
    /// Caption / input / trailing-buttons, with the caption column fixed so every page's
    /// inputs line up and the input column taking whatever is left.
    /// </summary>
    private static TableLayoutPanel NewGrid() {
        var grid = new TableLayoutPanel {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            // Room for the vertical scrollbar, so a long page does not clip its trailing buttons.
            Padding = new Padding(0, 0, 20, 0)
        };

        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, CaptionWidth));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, InputWidth));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        return grid;
    }

    private static void AddRow(TableLayoutPanel grid, string caption, Control input, Control? trailing = null) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        grid.Controls.Add(new Label {
            Text = caption,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0)
        }, 0, row);

        grid.Controls.Add(input, 1, row);

        // The input never spans into the trailing column, even with nothing in it: that column
        // auto-sizes to the widest buttons on the page, so every input on it ends up one width
        // and every Browse button lines up.
        if (trailing is not null) grid.Controls.Add(trailing, 2, row);
    }

    /// <summary>
    /// A checkbox row. Its own label is the caption, so it starts at the caption column and
    /// runs the full width rather than sitting indented under the inputs.
    /// </summary>
    private static void AddCheckRow(TableLayoutPanel grid, CheckBox check) => AddFullWidthRow(grid, check);

    private static void AddFullWidthRow(TableLayoutPanel grid, Control control) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        grid.Controls.Add(control, 0, row);
        grid.SetColumnSpan(control, 3);
    }

    /// <summary>A full-width note under the row it explains.</summary>
    private static void AddHint(TableLayoutPanel grid, string text) {
        int row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var hint = new Label {
            Text = text,
            AutoSize = true,
            // Capped at the input column: a page with no trailing buttons is only that wide,
            // and anything longer is clipped rather than wrapped.
            MaximumSize = new Size(InputWidth, 0),
            ForeColor = Theme.MutedText,
            Margin = new Padding(0, 0, 0, 12)
        };

        grid.Controls.Add(hint, 1, row);
        grid.SetColumnSpan(hint, 2);
    }

    private static FlowLayoutPanel Trailing(params Control[] controls) {
        var panel = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0), WrapContents = false };
        panel.Controls.AddRange(controls);

        return panel;
    }

    private Button BrowseFolderButton(TextBox target) {
        Button button = NewSmallButton("Browse...");
        button.Click += (_, _) => BrowseForFolder(target);

        return button;
    }

    private Button BrowseExecutableButton(TextBox target) {
        Button button = NewSmallButton("Browse...");
        button.Click += (_, _) => BrowseForExecutable(target);

        return button;
    }

    private Button TestToolButton(TextBox target) {
        Button button = NewSmallButton("Test");
        button.Click += async (_, _) => await TestToolAsync(target);
        _toolTip.SetToolTip(button, "Runs it once, to check that it is found and works.");

        return button;
    }

    private static TextBox NewTextBox() => new() {
        Dock = DockStyle.Fill,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 4)
    };

    private static NumericUpDown NewNumeric(int minimum, int maximum, int increment = 1) => new() {
        Minimum = minimum,
        Maximum = maximum,
        Increment = increment,
        Width = 110,
        Anchor = AnchorStyles.Left,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 4)
    };

    private static ComboBox NewCombo(string[] items) {
        var combo = new ComboBox {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 140,
            Anchor = AnchorStyles.Left,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Field,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 6, 4)
        };

        combo.Items.AddRange(items);

        return combo;
    }

    private static CheckBox NewCheckBox(string caption) => new() {
        Text = caption,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 6, 6, 6)
    };

    private static Button NewButton(string caption, Color background) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        BackColor = background,
        Margin = new Padding(6, 0, 0, 0),
        Padding = new Padding(6, 0, 6, 0)
    };

    private static Button NewSmallButton(string caption) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        Margin = new Padding(0, 4, 4, 4)
    };

    private void ConfigureToolTips() {
        _toolTip.SetToolTip(_txtAudioFolder, "The folder of voice clips that can be injected into a video's audio.");
        _toolTip.SetToolTip(_chkIncludeSubfolders, "Scans the input folder and every folder underneath it, instead of its top level only. A video is paired with the funscript of its own name wherever that sits, so files with the same name in different folders are reported as ambiguous.");
        _toolTip.SetToolTip(_txtTempFolder, "Where the normalized per-video segments are written before they are joined, in a folder of their own that is removed afterwards. Anything else in here is left alone.");
        _toolTip.SetToolTip(_txtOutputFolder, "Where the merged video and funscript are written. Blank means beside the application.");
        _toolTip.SetToolTip(_txtConcatListFile, "Scratch file listing the segments in concat order. Deleted when the run ends, whether it succeeded or not.");
        _toolTip.SetToolTip(_txtChapterMetadataFile, "Scratch file holding the FFMETADATA chapter markers embedded into the merged video.");
        _toolTip.SetToolTip(_txtFfmpegPath, "The ffmpeg executable used for encoding and concatenation. A bare name is looked up on PATH.");
        _toolTip.SetToolTip(_txtFfprobePath, "The ffprobe executable used to measure durations. A bare name is looked up on PATH.");

        _toolTip.SetToolTip(_chkNvenc, "Uses NVIDIA hardware acceleration for significantly faster video encoding. Requires a compatible NVIDIA GPU.");
        _toolTip.SetToolTip(_chkAv1, "Encodes the merged video in AV1 format (smaller file size, excellent quality). Uncheck to use standard H.264 for broader device support.");
        _toolTip.SetToolTip(_txtTargetResolution, "The frame size every segment is scaled and padded to, as width:height. All segments must share one size for the concat to work.");
        _toolTip.SetToolTip(_numTargetFps, "The frame rate every segment is converted to.");
        _toolTip.SetToolTip(_numParallelEncodes, "How many ffmpeg encodes run at once. Raise it to use more of the CPU or GPU; lower it if the machine becomes unusable during a run.");
        _toolTip.SetToolTip(_numAv1Quality, "Constant-quality value for av1_nvenc and libsvtav1. Lower is better quality and a larger file.");
        _toolTip.SetToolTip(_numH264Quality, "Constant-quality value for h264_nvenc and libx264. Lower is better quality and a larger file.");
        _toolTip.SetToolTip(_cboNvencPreset, "Speed/quality tradeoff for the NVENC encoders: p1 is fastest, p7 is the best quality.");
        _toolTip.SetToolTip(_cboAv1Preset, "Speed/quality tradeoff for software AV1: 0 is slowest and best, 13 is fastest.");
        _toolTip.SetToolTip(_cboX264Preset, "Speed/quality tradeoff for software H.264, from ultrafast to veryslow.");
        _toolTip.SetToolTip(_txtAudioBitrate, "AAC bitrate for every segment, in ffmpeg's form - for example 192k.");
        _toolTip.SetToolTip(_numAudioChannels, "Channel count every segment's audio is downmixed to. Mismatched channel counts break the concat.");
        _toolTip.SetToolTip(_numAudioSampleRate, "Sample rate every segment's audio is resampled to. Mismatched rates break the concat.");

        _toolTip.SetToolTip(_txtOutputName, "The base filename the main window starts with. Do not include extensions or axis names.");
        _toolTip.SetToolTip(_chkTransitionGaps, "Generates a stretch of black before each scene and gives the merged script that time too, so no axis has to jump to where the next scene starts.");
        _toolTip.SetToolTip(_numMaxAxisSpeed, "The speed limit that sizes each gap, in position units per second. Every axis parks halfway through, so the longest single move decides how much black is needed.");
        _toolTip.SetToolTip(_txtVideoExtensions, "Comma separated list of the file extensions treated as input videos, for example .mp4, .mkv.");

        _toolTip.SetToolTip(_chkSkipUnscripted, "Leaves a video out of the merge when no funscript shares its name. Each one that is skipped is named in the log. Unchecked, it is merged and plays unscripted.");
        _toolTip.SetToolTip(_chkCreditsSlides, "Adds slides after the last scene listing who each scene credits. Scenes that credit nobody are left off, and the slides get a Credits chapter of their own.");

        _toolTip.SetToolTip(_chkRememberBounds, "Reopens the window at the size and position it was last closed at.");
        _toolTip.SetToolTip(_chkRefreshOnLaunch, "Scans the input folder as soon as the app opens. Turn off if the folder is slow to read.");
        _toolTip.SetToolTip(_chkWarnOverwrite, "Asks for confirmation when a run is about to replace an existing merged video or script.");
        _toolTip.SetToolTip(_numLogFontSize, "Point size of the job log's monospaced font.");

        _toolTip.SetToolTip(_txtSortSource, "The voice pack folder to sort, for example Audio\\OpenNSFW VA. Laid out as Female or Male, then one folder per performer.");
        _toolTip.SetToolTip(_txtSortDestination, "Where the sorted folders are built. Keep it inside the audio library folder so the clips can be picked.");
        _toolTip.SetToolTip(_txtSortSummary, "How many clips go in each folder, and why any are skipped.");
        _toolTip.SetToolTip(_btnSortPreview, "Shows where every clip would go, without writing anything.");
        _toolTip.SetToolTip(_btnSortRun, "Builds the sorted folders and writes _manifest.csv beside them, listing where each clip went and why any were skipped.");

        _toolTip.SetToolTip(_btnDefaults, "Puts the settings on this page back to their defaults. Nothing is saved until OK.");

        _player.AddToolTips(_toolTip);
        _toolTip.CoverCaptions(_pageHost);
    }
}
