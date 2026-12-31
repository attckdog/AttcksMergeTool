using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>Merging a playlist from the player: its videos fill the list in place of the input folder's.</summary>
public sealed partial class MainForm
{
    /// <summary>The playlist being merged, or null while the list shows the input folder.</summary>
    private MergeProject? _project;

    /// <summary>The input folder's list and output name, kept while a project is open so they come back as they were.</summary>
    private (List<VideoSegmentSettings> Videos, string OutputName)? _inputFolderState;

    private readonly Label _lblListTitle = new() {
        Text = InputFolderTitle,
        AutoSize = true,
        Margin = new Padding(0, 6, 8, 5)
    };

    /// <summary>Picks the input folder. Hidden while a playlist is open, whose videos are not from there.</summary>
    private readonly Button _btnChooseInput = new ThemeButton {
        Text = "Input Folder...",
        AutoSize = true,
        Margin = new Padding(0, 0, 6, 5)
    };

    private readonly Button _btnCloseProject = new ThemeButton {
        Text = "Back to Input Folder",
        AutoSize = true,
        Visible = false,
        Margin = new Padding(0, 0, 6, 5)
    };

    private const string InputFolderTitle = "Detected Videos:";

    private FlowLayoutPanel BuildListHeader() {
        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0) };
        header.Controls.AddRange([_lblListTitle, _btnChooseInput, _btnCloseProject, _btnRefresh]);

        _btnChooseInput.Click += (_, _) => ChooseInputFolder();
        _btnCloseProject.Click += (_, _) => CloseProject();
        _toolTip.SetToolTip(_btnCloseProject, "Closes the playlist and shows the videos in the input folder again.");

        return header;
    }

    /// <summary>Asks for another input folder, and lists the videos in it.</summary>
    private void ChooseInputFolder() {
        using var dialog = new FolderBrowserDialog {
            Description = "Choose the folder with the videos and funscripts to merge",
            UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(InputFolder) ? InputFolder : AppContext.BaseDirectory
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (string.Equals(dialog.SelectedPath, InputFolder, StringComparison.OrdinalIgnoreCase)) return;

        if (HasEdits(_videoSettings)) {
            DialogResult answer = MessageBox.Show(this,
                "Change the input folder? The trims, audio and disabled videos set for the current one will be lost.",
                "Input Folder", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);

            if (answer != DialogResult.OK) return;
        }

        _settings.InputFolder = dialog.SelectedPath;
        SaveSettings();
        UpdateInputFolderToolTip();

        _logger.Log($"Input folder: {InputFolder}");
        LoadInputFiles();
    }

    private void UpdateInputFolderToolTip() =>
        _toolTip.SetToolTip(_btnChooseInput, $"Chooses the folder scanned for source videos and funscripts. Now: {InputFolder}");

    /// <summary>Puts <paramref name="project"/>'s videos in the list, ready to arrange, trim and merge.</summary>
    private void OpenProject(MergeProject project) {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();

        if (_jobCancellation is not null) {
            MessageBox.Show(this, "A merge is running. Open the playlist again when it has finished.",
                "Merge Playlist", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (_project is { } open && HasEdits(_videoSettings)) {
            DialogResult answer = MessageBox.Show(this,
                $"The playlist {open.Name} is open, with trims, audio or disabled videos set. Replace it with {project.Name} and lose them?",
                "Merge Playlist", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);

            if (answer != DialogResult.OK) return;
        }

        _inputFolderState ??= ([.. _videoSettings], _txtOutputName.Text);
        _project = project;

        ShowProjectState([], project.OutputName);

        _logger.Log($"Opened the playlist {project.Name}: {_videoSettings.Count} videos. The files stay where they are.", LogLevel.Success);
    }

    private void CloseProject() {
        if (_project is null || _inputFolderState is not { } before || _jobCancellation is not null) return;

        if (HasEdits(_videoSettings)) {
            DialogResult answer = MessageBox.Show(this,
                $"Close the playlist {_project.Name}? The trims, audio and disabled videos set for it will be lost.",
                "Close Playlist", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);

            if (answer != DialogResult.OK) return;
        }

        _project = null;
        _inputFolderState = null;

        ShowProjectState(before.Videos, before.OutputName);
    }

    private void ShowProjectState(List<VideoSegmentSettings> videos, string outputName) {
        // Rows of the list being left must not stay on show if the new one cannot be read.
        CancelDetailScan();
        _videoSettings.Clear();
        _videoSettings.AddRange(videos);
        _details.Clear();
        _scenes = null;

        _txtOutputName.Text = outputName;
        _lblListTitle.Text = _project is { } project ? $"Playlist: {project.Name}" : InputFolderTitle;
        _btnCloseProject.Visible = _project is not null;
        _btnChooseInput.Visible = _project is null;

        RefreshVideoList();
        LoadInputFiles();
        ScheduleScriptViewerUpdate();
    }

    private static bool HasEdits(IEnumerable<VideoSegmentSettings> videos) =>
        videos.Any(video => video.UseTrim || !video.Enabled || video.Voice is not null);

    /// <summary>
    /// The scripts of each video in the list, keyed by its path, as a merge would find them:
    /// by name in the input folder, or as the open playlist has them.
    /// </summary>
    private Dictionary<string, SceneScripts> FindScenes() {
        var scenes = new Dictionary<string, SceneScripts>(StringComparer.OrdinalIgnoreCase);

        if (_project is { } project) {
            foreach (MergeProjectScene scene in project.CurrentScenes(_settings.VideoExtensions)) {
                if (scene.Scripts is { } scripts) scenes[scene.VideoPath] = scripts;
            }

            return scenes;
        }

        Dictionary<string, SceneScripts> byName = SceneScriptIndex
            .Build(InputFolder, _settings.VideoExtensions, InputScan)
            .ToDictionary(scene => scene.Name, StringComparer.OrdinalIgnoreCase);

        foreach (VideoSegmentSettings video in _videoSettings) {
            if (byName.GetValueOrDefault(Path.GetFileNameWithoutExtension(video.FilePath)) is { } scripts) scenes[video.FilePath] = scripts;
        }

        return scenes;
    }
}
