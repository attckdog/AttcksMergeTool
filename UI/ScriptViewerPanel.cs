using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// The script viewer: an Open button and the <see cref="ScriptWaveformView"/> below it. A
/// funscript or a video can also be dropped onto it. Opening any one file of a scene - the
/// video, the main script or a per-axis file - shows every axis of that scene.
/// </summary>
public sealed class ScriptViewerPanel : Panel
{
    private readonly ScriptWaveformView _view = new() { Dock = DockStyle.Fill };

    private readonly Label _lblFile = new() {
        AutoSize = true,
        ForeColor = Theme.MutedText,
        Margin = new Padding(8, 8, 0, 0)
    };

    private CancellationTokenSource? _loading;

    /// <param name="allowBrowsing">
    /// Offer the Open button and accept dropped files. Off where the viewer follows something
    /// else, such as the selected video, and a file picked by hand would only be replaced.
    /// </param>
    public ScriptViewerPanel(bool allowBrowsing = true) {
        Dock = DockStyle.Fill;
        BackColor = Theme.Window;
        AllowDrop = allowBrowsing;

        var open = new Button {
            Text = "Open...",
            AutoSize = true,
            ForeColor = Color.White,
            BackColor = Theme.SecondaryAction,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 4, 4, 4)
        };
        open.Click += async (_, _) => await BrowseAsync();

        var bar = new FlowLayoutPanel {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(0, 0, 0, 6)
        };
        if (allowBrowsing) bar.Controls.Add(open);
        bar.Controls.Add(_lblFile);

        _view.EmptyMessage = allowBrowsing
            ? "Open a funscript or a video, or drop one here, to see the scene's axes."
            : "Select a video to see its script.";
        _view.AllowDrop = allowBrowsing;

        _lblFile.Text = "Speeds are in position units per second. Hover the rows to read time and position.";

        Controls.Add(_view);
        Controls.Add(bar);

        if (!allowBrowsing) return;

        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;
        _view.DragEnter += OnDragEnter;
        _view.DragDrop += OnDragDrop;
    }

    /// <summary>Shows <paramref name="scene"/>, read fresh from disk.</summary>
    public Task ShowAsync(SceneScripts scene) =>
        LoadAsync(async token => (ScriptOverview?)await ScriptAnalysis.LoadAsync(scene, token), scene.MainScriptPath ?? scene.Name);

    /// <summary>Clears the view and shows <paramref name="message"/> in its place.</summary>
    public void ShowMessage(string message, string? source = null) {
        _loading?.Cancel();
        UseWaitCursor = false;

        _view.Overview = null;
        _view.EmptyMessage = message;
        if (source is not null) _lblFile.Text = source;
    }

    /// <summary>Shows the scene <paramref name="path"/> belongs to.</summary>
    public Task ShowFileAsync(string path) =>
        LoadAsync(token => ScriptAnalysis.LoadFileAsync(path, token), path);

    private async Task LoadAsync(Func<CancellationToken, Task<ScriptOverview?>> load, string source) {
        _loading?.Cancel();
        var loading = new CancellationTokenSource();
        _loading = loading;

        _lblFile.Text = $"Reading {source}...";
        UseWaitCursor = true;

        try {
            ScriptOverview? overview = await Task.Run(() => load(loading.Token), loading.Token);
            if (loading.IsCancellationRequested) return;

            _view.Overview = overview is { Tracks.Count: > 0 } ? overview : null;
            _view.EmptyMessage = overview is null
                ? $"No funscript found for {Path.GetFileName(source)}."
                : $"{Path.GetFileName(source)} has no keyframes.";
            _lblFile.Text = source;
        } catch (OperationCanceledException) {
            // A newer file was opened while this one was reading.
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) {
            _view.Overview = null;
            _view.EmptyMessage = $"Could not read {Path.GetFileName(source)}: {ex.Message}";
            _lblFile.Text = source;
        } finally {
            if (_loading == loading) UseWaitCursor = false;
        }
    }

    private async Task BrowseAsync() {
        string extensions = string.Join(";", MediaFileScanner.VideoExtensions.Select(extension => "*" + extension));

        using var dialog = new OpenFileDialog {
            Title = "Open a funscript or video",
            Filter = $"Funscripts and videos|*{MediaFileScanner.FunscriptExtension};{extensions}|Funscripts|*{MediaFileScanner.FunscriptExtension}|All files|*.*"
        };

        if (dialog.ShowDialog(FindForm()) == DialogResult.OK) await ShowFileAsync(dialog.FileName);
    }

    private void OnDragEnter(object? sender, DragEventArgs e) {
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void OnDragDrop(object? sender, DragEventArgs e) {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) await ShowFileAsync(files[0]);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _loading?.Cancel();
            _loading?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>The script viewer in a window of its own, for opening straight from the video list.</summary>
public sealed class ScriptViewerForm : Form
{
    public ScriptViewerForm() {
        Text = "Script Viewer";
        Size = new Size(1500, 640);
        MinimumSize = new Size(700, 300);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Padding = new Padding(10);
        ShowInTaskbar = false;

        Controls.Add(Viewer);
    }

    public ScriptViewerPanel Viewer { get; } = new();
}
