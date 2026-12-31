using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>The app's views, in the order of the list down the left of the window.</summary>
public enum AppView
{
    Library,
    Player,
    Tools
}

/// <summary>
/// The application window: the list of views down the left, and the one on show beside it. It owns
/// the settings and the library, which every view works from, and passes on what one view asks of
/// another.
/// </summary>
/// <remarks>
/// The player and the tools are made when first opened. After that they stay: a video plays on, and
/// a merge runs on, while another view is on show.
/// </remarks>
public sealed class MainForm : Form
{
    /// <summary>The size the window opens at when there is nothing saved to restore, screen permitting.</summary>
    private static readonly Size PreferredWindowSize = new(2000, 1300);

    private readonly VideoLibrary _library;
    private readonly LibraryView _libraryView;
    private PlayerView? _playerView;
    private ToolsView? _toolsView;

    /// <summary>
    /// The persisted settings, and the only mutable copy of them. The settings window writes what
    /// was changed in it here, once OK is pressed.
    /// </summary>
    private readonly AppSettings _settings;

    // Characters of the icon font that comes with Windows 10 and 11.
    private const string IconFontName = "Segoe MDL2 Assets";
    private const string ViewIcons = "\uE8F1\uE768\uE90F";
    private const string MenuIcon = "\uE700";
    private const string SettingsIcon = "\uE713";

    private readonly NavList _nav = new();
    private readonly Button _btnMenu = new ThemeButton { Text = MenuIcon, Dock = DockStyle.Left, BackColor = Theme.SidePanel, TabStop = false };
    private Font? _iconFont;
    private readonly Tips _toolTip = new();
    private readonly Panel _rail = new() { Dock = DockStyle.Left, BackColor = Theme.SidePanel, Padding = new Padding(8) };
    private readonly Panel _host = new() { Dock = DockStyle.Fill, BackColor = Theme.Window };
    private readonly NowPlayingBar _nowPlaying = new();
    private readonly Button _btnSettings = new ThemeButton { Text = "Settings", Dock = DockStyle.Bottom };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };

    /// <summary>Said in the player's place when its video engine would not start.</summary>
    private readonly Label _lblNoPlayer = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.MutedText, Visible = false };

    private AppView _view = AppView.Library;
    private bool _fullscreen;
    private FormWindowState _windowedState;
    private Rectangle _windowedBounds;

    /// <summary>Set when the window was closed mid-merge, so that it closes once the merge has unwound.</summary>
    private bool _closePending;

    private bool _saveFailed;

    public MainForm() {
        // First: everything below reads them.
        _settings = SettingsStore.Default.Load();

        _library = new VideoLibrary(() => _settings, SaveSettings);
        _libraryView = new LibraryView(_library, SaveSettings, () => MergeOptions.FromSettings(_settings).FfmpegPath, () => _videoPlaying);

        BuildUi();
        WireLibrary();
    }

    /// <summary>Read by the background picture maker, which may not touch the player itself.</summary>
    private volatile bool _videoPlaying;

    private void BuildUi() {
        Text = AppTitle;
        Icon = AppIcon.Window;
        MinimumSize = new Size(900, 600);
        Size = DefaultWindowSize();
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        foreach (AppView view in Enum.GetValues<AppView>()) _nav.Items.Add(view.ToString());
        _nav.TabStop = false;
        _nav.SelectedIndex = 0;
        _nav.SelectedIndexChanged += (_, _) => {
            if (_nav.SelectedIndex >= 0) Navigate((AppView)_nav.SelectedIndex);
        };

        _btnSettings.Height = Font.Height + LogicalToDeviceUnits(14);
        _btnSettings.TabStop = false;
        _toolTip.SetToolTip(_nav, point => _nav.RowAt(point) is var row && ViewTip(row) is { } tip ? Named(((AppView)row).ToString(), tip) : null);
        _toolTip.SetToolTip(_btnSettings, _ => Named("Settings", "Folders, device, merging and everything else, with help and about."));
        _toolTip.SetToolTip(_btnMenu, _ => _settings.MenuCollapsed ? "Shows the names in this menu. (Ctrl+B)" : "Shrinks this menu to its icons. (Ctrl+B)");
        _btnSettings.Click += (_, _) => OpenSettings(_settingsPage);
        _btnSettings.AccessibleName = "Settings";
        _btnMenu.AccessibleName = "Collapse or expand the menu";
        _btnMenu.Click += (_, _) => ToggleMenu();

        _iconFont = new Font(IconFontName, Font.Size * 1.2F);
        _btnMenu.Font = _iconFont;
        _btnMenu.Width = _nav.IconColumn;
        _nav.UseIcons(ViewIcons, _iconFont);

        var menuRow = new Panel { Dock = DockStyle.Top, Height = _btnSettings.Height + LogicalToDeviceUnits(6), Padding = new Padding(0, 0, 0, LogicalToDeviceUnits(6)) };
        menuRow.Controls.Add(_btnMenu);
        _rail.Controls.Add(_nav);
        _rail.Controls.Add(menuRow);
        _rail.Controls.Add(_btnSettings);
        ApplyMenu();

        _nowPlaying.OpenRequested += () => Navigate(AppView.Player);
        _nowPlaying.Pressed += command => _playerView?.Execute(command);
        _timer.Tick += (_, _) => UpdateNowPlaying();

        _host.Controls.Add(_libraryView);
        _host.Controls.Add(_lblNoPlayer);

        // Fill first, then the edges from innermost outward.
        Controls.Add(_host);
        Controls.Add(_nowPlaying);
        Controls.Add(_rail);
    }

    private const string AppTitle = "Attcks Funscript & Video Merger";

    private void WireLibrary() {
        _libraryView.PlayRequested += request => {
            Navigate(AppView.Player);
            _playerView?.PlayFrom(request.Title, request.Videos, request.Start, request.Playlist);
        };
        _libraryView.MergeRequested += project => {
            Navigate(AppView.Tools);
            Tools.Show(ToolPage.Merge);
            Tools.Merge.OpenProject(project);
        };
        _libraryView.FoldersRequested += () => OpenSettings(SettingsPage.Library);
        _libraryView.Deleting += items => _playerView?.Release(items);
        _libraryView.ScriptsWritten += videos => _playerView?.ScriptsWritten(videos);
    }

    // --- The menu ---

    private static string? ViewTip(int row) => row switch {
        (int)AppView.Library => "Browse, search and organise your videos. (Ctrl+1)",
        (int)AppView.Player => "Watch a video with its script, and drive your device. (Ctrl+2)",
        (int)AppView.Tools => "Merge videos, tidy up many scripts at once, sort videos and view scripts. (Ctrl+3)",
        _ => null
    };

    /// <summary>A tip that starts with the name, when the menu itself does not show it.</summary>
    private string Named(string name, string tip) => _settings.MenuCollapsed ? $"{name}\n{tip}" : tip;

    private void ToggleMenu() {
        _settings.MenuCollapsed = !_settings.MenuCollapsed;
        ApplyMenu();
        SaveSettings();

        // Off the button, so that the keys go on to the view.
        if (!_btnMenu.Focused) return;
        ActiveControl = null;
        if (_view == AppView.Library) _libraryView.FocusList();
    }

    /// <summary>Shows the menu in full or as icons, as the settings say.</summary>
    private void ApplyMenu() {
        bool collapsed = _settings.MenuCollapsed;
        _nav.IconsOnly = collapsed;
        _btnSettings.Text = collapsed ? SettingsIcon : "Settings";
        _btnSettings.Font = collapsed ? _iconFont : null;
        _rail.Width = collapsed
            ? _nav.IconColumn + _rail.Padding.Horizontal
            : Math.Max(_nav.FittedWidth, _btnSettings.PreferredSize.Width) + LogicalToDeviceUnits(20);
    }

    // --- Views ---

    /// <summary>Puts another view on show.</summary>
    public void Navigate(AppView view) {
        if (_nav.SelectedIndex != (int)view) {
            // Comes back here.
            _nav.SelectedIndex = (int)view;
            return;
        }

        if (view == _view) return;

        if (_view == AppView.Tools) LeaveTools();
        _view = view;

        Control? shown = view switch {
            AppView.Library => _libraryView,
            AppView.Player => Player(),
            _ => Tools
        };

        // The new one first, so that the window does not show through between the two.
        if (shown is not null) {
            shown.Visible = true;
            shown.BringToFront();
        }
        foreach (Control other in _host.Controls) other.Visible = other == (shown ?? _lblNoPlayer);

        UpdateNowPlaying();

        // Off the list of views, or its arrow keys and the player's would fight over the keyboard.
        ActiveControl = null;
        if (view == AppView.Library) _libraryView.FocusList();
    }

    /// <summary>The player, started if it is not yet; null when VLC will not start.</summary>
    private PlayerView? Player() {
        if (_playerView is not null) return _playerView;

        try {
            _playerView = new PlayerView(_library, SaveSettings) { Visible = false };
        } catch (Exception ex) when (ex is LibVLCSharp.Shared.VLCException or DllNotFoundException or BadImageFormatException) {
            _lblNoPlayer.Text = $"The player could not start its video engine.\n\n{ex.Message}";
            return null;
        }

        _playerView.FullscreenChanged += SetFullscreen;
        _playerView.SettingsRequested += () => OpenSettings(SettingsPage.Device);
        _playerView.SearchRequested += () => {
            Navigate(AppView.Library);
            _libraryView.FocusSearch();
        };
        _host.Controls.Add(_playerView);

        return _playerView;
    }

    private ToolsView Tools {
        get {
            if (_toolsView is not null) return _toolsView;

            _toolsView = new ToolsView(() => _settings, SaveSettings, _library.SettingsEdited) { Visible = false };
            _toolsView.Merge.BusyChanged += () => {
                if (!_closePending || _toolsView.Merge.Busy) return;

                // Once the merge is done with its own ending.
                BeginInvoke(Close);
            };
            _host.Controls.Add(_toolsView);

            return _toolsView;
        }
    }

    /// <summary>Keeps what the tools were set up with, and has the library take up what they did to the files.</summary>
    private void LeaveTools() {
        if (_toolsView is not { } tools) return;

        tools.CommitSettings();
        SaveSettings();

        bool moved = tools.TakeMovedFiles();
        if (moved) tools.Merge.FilesMoved();

        // Scripts linked to videos by Find Alternates show up in a scan as well.
        if (moved || !_settings.Player.Alternates.SequenceEqual(_knownAlternates)) {
            _knownAlternates = [.. _settings.Player.Alternates];
            if (_library.Items.Count > 0) _ = _library.ScanAsync(full: false);
        }
    }

    private List<ScriptAlternate> _knownAlternates = [];

    private void UpdateNowPlaying() {
        PlayerView? player = _playerView;
        _videoPlaying = player?.IsPlaying ?? false;
        _libraryView.SetPlaying(player?.Current?.VideoPath);

        bool show = player is { HasVideo: true } && _view != AppView.Player && !_fullscreen;
        if (show) _nowPlaying.Show(player!.Current!.Name, player.TimeText, player.IsPlaying);
        if (_nowPlaying.Visible != show) _nowPlaying.Visible = show;

        string title = player is { HasVideo: true } ? $"{player.Current!.Name} - {AppTitle}" : AppTitle;
        if (Text != title) Text = title;
    }

    // --- Keys ---

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if (keyData is (Keys.Control | Keys.D1) or (Keys.Control | Keys.D2) or (Keys.Control | Keys.D3) && !_fullscreen) {
            Navigate((AppView)((keyData & Keys.KeyCode) - Keys.D1));
            return true;
        }

        if (keyData == (Keys.Control | Keys.B) && !_fullscreen) {
            ToggleMenu();
            return true;
        }

        Control? focused = FocusedControl();
        bool typing = focused is TextBoxBase or UpDownBase or ComboBox || focused?.Parent is UpDownBase;

        bool handled = _view switch {
            AppView.Player => _playerView?.HandleKey(keyData, typing) ?? false,
            AppView.Library => _libraryView.HandleKey(keyData, typing, RunPlayerCommand),
            _ => false
        };

        return handled || base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Runs a player command given in the library, if the player has something to run it on.</summary>
    private bool RunPlayerCommand(PlayerCommand command) {
        if (command == PlayerCommand.ShowKeys) {
            PlayerView.ShowKeys(this);
            return true;
        }

        if (_playerView is not { } player || (!player.HasVideo && player.Device is null)) return false;

        player.Execute(command);
        return true;
    }

    /// <summary>
    /// The control with the focus. The form's own <see cref="ContainerControl.ActiveControl"/>
    /// stops at the first container on the way down, so it never names a field inside a view.
    /// </summary>
    private Control? FocusedControl() {
        Control? control = ActiveControl;

        while (control is ContainerControl { ActiveControl: { } inner } && inner != control) control = inner;

        return control;
    }

    // --- Settings ---

    /// <summary>The page the settings were last closed on, to open there again.</summary>
    private SettingsPage _settingsPage;

    /// <summary>
    /// Opens the settings and takes up what was changed. Saving here rather than on exit is what
    /// makes them survive a crash mid-job.
    /// </summary>
    private void OpenSettings(SettingsPage page) {
        // Editing paths mid-job would leave the job on the old ones, and the log reporting folders
        // it is not using. The library and device can be changed all the same.
        bool toolsIdle = _toolsView is not { } open || !(open.Merge.Busy || open.FilesBusy);

        // What is typed in the tools but not saved yet, or the dialog would bring back the old.
        if (toolsIdle) _toolsView?.CommitSettings();

        using var dialog = new SettingsForm(_settings, page, toolsIdle, () => _playerView?.Device, _libraryView.Remaker, _libraryView.PreviewRemaker);
        DialogResult answer = dialog.ShowDialog(this);
        _settingsPage = dialog.Page;
        if (answer != DialogResult.OK) return;

        AppSettings previous = _settings.Clone();
        dialog.ApplyTo(_settings);
        SaveSettings();

        _libraryView.SettingsReplaced();
        _playerView?.SettingsReplaced();
        if (toolsIdle) _toolsView?.Merge.SettingsReplaced(previous);

        PlayerSettings before = previous.Player, after = _settings.Player;
        bool foldersChanged = !before.VideoFolders.SequenceEqual(after.VideoFolders)
                              || !before.ScriptFolders.SequenceEqual(after.ScriptFolders)
                              || before.IncludeSubfolders != after.IncludeSubfolders
                              || before.HideCopies != after.HideCopies;
        bool kindsChanged = after.VideoFolders.Count > 0 && !previous.VideoExtensions.SequenceEqual(_settings.VideoExtensions);

        if (foldersChanged || kindsChanged) _ = _library.ScanAsync(full: false);
    }

    /// <summary>
    /// Writes the settings out, saying once if it fails rather than throwing. Losing a preference
    /// is an annoyance; taking the window down over it would not be.
    /// </summary>
    private void SaveSettings() {
        if (SettingsStore.Default.TrySave(_settings, out string? error)) {
            _saveFailed = false;
            return;
        }

        if (_saveFailed) return;

        _saveFailed = true;
        _libraryView.ShowMessage($"Could not save settings to {SettingsStore.Default.FilePath}: {error}");
    }

    // --- The window ---

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);
        RestoreWindowBounds();
    }

    protected override async void OnShown(EventArgs e) {
        base.OnShown(e);

        _knownAlternates = [.. _settings.Player.Alternates];
        _timer.Start();
        _libraryView.FocusList();

        await _library.OpenAsync();
    }

    /// <summary>Gives the player the whole screen, or takes it back.</summary>
    private void SetFullscreen(bool fullscreen) {
        _fullscreen = fullscreen;
        SuspendLayout();
        _rail.Visible = !fullscreen;

        if (fullscreen) {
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

        ResumeLayout();
    }

    /// <summary>
    /// Closing mid-merge would pull the log from under the threads still writing to it, so the
    /// merge is cancelled first and the close comes back round once it has unwound. A tool moving
    /// files is left to finish.
    /// </summary>
    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (_toolsView is { FilesBusy: true }) {
            e.Cancel = true;
            Navigate(AppView.Tools);
            MessageBox.Show(this, "A tool is still working on your files. Close the app when it has finished.", AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        } else if (_toolsView is { Merge.Busy: true } tools) {
            e.Cancel = true;
            _closePending = true;
            tools.Merge.RequestCancellation();
        }

        base.OnFormClosing(e);
        if (e.Cancel) return;

        _timer.Stop();
        _libraryView.Shutdown();

        // While it can still home the device.
        _playerView?.Shutdown();
        _toolsView?.CommitSettings();
        if (_settings.RememberWindowBounds) CaptureWindowBounds();

        SaveSettings();
        _library.Dispose();
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _toolTip.Dispose();
            _timer.Dispose();
            _iconFont?.Dispose();
            _library.Dispose();
        }

        base.Dispose(disposing);
    }

    private static Size DefaultWindowSize() {
        Rectangle workingArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(Point.Empty, PreferredWindowSize);

        return new Size(
            Math.Min(PreferredWindowSize.Width, workingArea.Width),
            Math.Min(PreferredWindowSize.Height, workingArea.Height));
    }

    private void RestoreWindowBounds() {
        if (!_settings.RememberWindowBounds || _settings.WindowWidth <= 0 || _settings.WindowHeight <= 0) {
            return;
        }

        var bounds = new Rectangle(
            _settings.WindowX, _settings.WindowY, _settings.WindowWidth, _settings.WindowHeight);

        // A position saved on a monitor that is no longer attached would put the window
        // somewhere the user cannot drag it back from, so only the size survives that case.
        if (Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(bounds))) {
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
        } else {
            Size = bounds.Size;
        }

        if (_settings.WindowMaximized) WindowState = FormWindowState.Maximized;
    }

    /// <summary>
    /// Records the window geometry to restore next launch, as it was before going fullscreen.
    /// </summary>
    /// <remarks>
    /// <see cref="Control.Bounds"/> while the window is normal, and
    /// <see cref="Form.RestoreBounds"/> only when it is not. Neither alone is right:
    /// <c>Bounds</c> while maximized is the whole screen, which would pin the window to the
    /// monitor's edges next launch, but <c>RestoreBounds</c> is only tracked once the window
    /// has changed state, and before that it still reports the size this form was built with
    /// rather than whatever the user dragged it to.
    /// </remarks>
    private void CaptureWindowBounds() {
        FormWindowState state = _fullscreen ? _windowedState : WindowState;
        Rectangle bounds = _fullscreen ? _windowedBounds : state == FormWindowState.Normal ? Bounds : RestoreBounds;

        _settings.WindowX = bounds.X;
        _settings.WindowY = bounds.Y;
        _settings.WindowWidth = bounds.Width;
        _settings.WindowHeight = bounds.Height;
        _settings.WindowMaximized = state == FormWindowState.Maximized;
    }
}
