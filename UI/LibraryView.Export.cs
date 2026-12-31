using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>What the library hands on to the rest of the app: learned motion as funscripts, and playlists to merge.</summary>
public sealed partial class LibraryView
{
    private bool _exporting;

    /// <summary>
    /// Writes learned motion as per-axis funscripts for the selected videos, for the axes they
    /// have no script for, once the user has confirmed it.
    /// </summary>
    private async Task ExportLearnedMotionAsync() {
        if (_exporting) return;

        List<PlayerItem> items = SelectedItems();
        if (items.Count == 0) return;

        _exporting = true;

        try {
            string library = MergeOptions.ResolvePath(MotionPatternLibrary.DefaultFileName);
            MotionPatternLibrary? patterns = await Task.Run(() => MotionPatternLibrary.Load(library));
            if (IsDisposed) return;

            // Copied, so a change in Settings meanwhile cannot reach the export.
            AxisRange[] ranges = [.. Settings.Axes.Select(axis => axis.Clone())];
            IReadOnlyList<(string Axis, MotionSettings Motion)> axes = patterns is null ? [] : LearnedMotionExporter.AxesFor(ranges, patterns);

            if (patterns is null || axes.Count == 0) {
                MessageBox.Show(this,
                    "No motion has been learned for these axes yet. In Settings, Library and Device, open an axis's Motion and click Learn from My Scripts.",
                    "Export Learned Motion", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string names = string.Join(", ", axes.Select(entry => FunscriptAxisMap.AliasOf(entry.Axis)));

            DialogResult answer = MessageBox.Show(this,
                $"Write learned motion for {Videos(items.Count)} as funscripts?\n\nAxes: {names}\n\n"
                + "The files go beside each video's main script. Axes that already have a script are left alone, and no file is replaced.",
                "Export Learned Motion", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);

            if (answer != DialogResult.OK) return;

            await ExportAsync(items, patterns, axes);
        } finally {
            _exporting = false;
        }
    }

    /// <summary>Stops an export under way, for the window closing.</summary>
    public void Shutdown() => _closing.Cancel();

    private readonly CancellationTokenSource _closing = new();

    private async Task ExportAsync(List<PlayerItem> items, MotionPatternLibrary patterns, IReadOnlyList<(string Axis, MotionSettings Motion)> axes) {
        CancellationToken closing = _closing.Token;
        var exported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        int files = 0;

        for (int i = 0; i < items.Count; i++) {
            PlayerItem item = items[i];
            ShowMessage($"Exporting motion {i + 1:N0} of {items.Count:N0}: {item.Name}");

            try {
                LearnedExportResult result = await Task.Run(() => LearnedMotionExporter.ExportAsync(item.Scene, patterns, axes, closing), closing);

                if (result.Skipped is { } reason) {
                    skipped.Add($"{item.Name}: {reason}");
                } else {
                    files += result.Written.Count;
                    exported.Add(item.VideoPath);
                }
            } catch (OperationCanceledException) {
                return;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                skipped.Add($"{item.Name}: {ex.Message}");
            }

            if (IsDisposed) return;
        }

        if (exported.Count > 0) {
            await _library.ScanAsync(full: false);
            if (IsDisposed) return;

            // The video playing may have just gained axes.
            ScriptsWritten?.Invoke(exported);
        }

        string summary = $"Made {files:N0} funscript{(files == 1 ? "" : "s")} for {Videos(exported.Count)}";
        ShowMessage(summary);

        if (skipped.Count == 0) return;

        const int Listed = 15;
        string rest = skipped.Count > Listed ? $"\n...and {skipped.Count - Listed:N0} more" : string.Empty;
        MessageBox.Show(this, $"{summary}.\n\nNothing was made for:\n{string.Join("\n", skipped.Take(Listed))}{rest}",
            "Export Learned Motion", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>Opens a playlist in the merge tool, all of it, whatever the filters hide.</summary>
    private void MergePlaylist(Playlist playlist) {
        MergeProject project = MergeProject.FromPlaylist(playlist, _library.Items);

        if (project.Scenes.Count == 0) {
            ShowMessage($"None of the videos in {playlist.Name} are in the library just now");
            return;
        }

        int missing = playlist.Videos.Count - project.Scenes.Count;

        if (missing > 0) {
            DialogResult answer = MessageBox.Show(this,
                $"{Videos(missing)} of {playlist.Name} cannot be found just now and will be left out. Continue with the other {project.Scenes.Count:N0}?",
                "Merge Playlist", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);

            if (answer != DialogResult.OK) return;
        }

        MergeRequested?.Invoke(project);
    }
}
