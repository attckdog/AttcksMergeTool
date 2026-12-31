using System.Collections.Concurrent;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>Videos with more than one script: picking one, and linking and unlinking others.</summary>
public sealed partial class PlayerForm
{
    private readonly Button _btnScript = NewButton("Script \u25BE");
    private readonly ContextMenuStrip _scriptMenu = new();

    /// <summary>Who made each script, as far as they have been read, by path; empty when it does not say.</summary>
    private readonly ConcurrentDictionary<string, string> _authors = new(StringComparer.OrdinalIgnoreCase);

    private void BuildScriptPicker() {
        Theme.StyleMenu(_scriptMenu);
        _btnScript.Enabled = false;
        _btnScript.Click += (_, _) => {
            if (_current is not { } item) return;

            FillScriptMenu(_scriptMenu.Items, item);
            _scriptMenu.Show(_btnScript, new Point(0, _btnScript.Height));
        };
    }

    private void UpdateScriptButton() {
        PlayerItem? item = _current;
        bool several = item is { Versions.Count: > 1 };

        _btnScript.Enabled = item is not null;
        _btnScript.Text = several ? $"Script {item!.VersionIndex + 1}/{item.Versions.Count} \u25BE" : "Script \u25BE";
        _toolTip.SetToolTip(_btnScript, several
            ? $"{LabelOf(item!, item!.Versions[Math.Max(0, item.VersionIndex)])}\nPick another of this video's scripts. (V)"
            : "Add another script for this video.");
    }

    private string LabelOf(PlayerItem item, ScriptVersion version) => item.LabelOf(version, _authors.GetValueOrDefault(version.Key));

    /// <summary>Every script of <paramref name="item"/> to pick from, then adding and removing links.</summary>
    private void FillScriptMenu(ToolStripItemCollection items, PlayerItem item) {
        items.Clear();

        foreach (ScriptVersion version in item.Versions) {
            // An & in a name would underline the letter after it.
            var pick = new ToolStripMenuItem(Escaped(LabelOf(item, version))) {
                Checked = version.Scene == item.Scene,
                ToolTipText = version.Key
            };
            pick.Click += (_, _) => PickScript(item, version);
            items.Add(pick);

            if (!_authors.ContainsKey(version.Key)) _ = NameAuthorAsync(pick, item, version);
        }

        if (item.Versions.Count > 0) items.Add(new ToolStripSeparator());

        var add = new ToolStripMenuItem("Add Alternate Script...");
        add.Click += async (_, _) => await AddAlternatesAsync(item);
        items.Add(add);

        List<ScriptVersion> linked = [.. item.Versions.Where(version => version.Linked)];
        if (linked.Count == 0) return;

        var remove = new ToolStripMenuItem("Remove Alternate");
        foreach (ScriptVersion version in linked) {
            var entry = new ToolStripMenuItem(Escaped(LabelOf(item, version))) { ToolTipText = "Only unlinks it from the video. The file is not touched." };
            entry.Click += (_, _) => RemoveAlternate(item, version);
            remove.DropDownItems.Add(entry);
        }
        items.Add(remove);
    }

    private static string Escaped(string text) => text.Replace("&", "&&");

    private async Task NameAuthorAsync(ToolStripMenuItem entry, PlayerItem item, ScriptVersion version) {
        await ReadAuthorAsync(version);
        if (!IsDisposed && !entry.IsDisposed) entry.Text = Escaped(LabelOf(item, version));
    }

    private async Task ReadAuthorAsync(ScriptVersion version) {
        if (_authors.ContainsKey(version.Key)) return;

        SceneCredits credits = await Task.Run(() => SceneCreditsReader.ReadAsync(version.Scene.Name, version.Scene with { SiblingScriptPaths = [] }));
        _authors[version.Key] = string.Join(", ", credits.Creators);
    }

    /// <summary>Reads the authors ahead of the menu being opened, or the script key pressed.</summary>
    private async void ReadAuthors(PlayerItem item) {
        if (item.Versions.Count < 2) return;

        foreach (ScriptVersion version in item.Versions) await ReadAuthorAsync(version);
        if (!IsDisposed) UpdateScriptButton();
    }

    /// <summary>Plays <paramref name="item"/> with this script from now on, straight away if it is playing.</summary>
    private void PickScript(PlayerItem item, ScriptVersion version) {
        // The first is what is used anyway, so only another is worth remembering.
        if (version.Key == item.Versions[0].Key) Settings.ScriptChoices.Remove(item.VideoPath);
        else Settings.ScriptChoices[item.VideoPath] = version.Key;

        _saveSettings();
        ReplaceItems([item with { Scene = version.Scene }]);
        ShowMessage($"Script: {LabelOf(item, version)}");
    }

    private void NextScript() {
        if (FlagTarget is not { } item) return;

        if (item.Versions.Count < 2) {
            ShowMessage(item.Versions.Count == 0 ? "This video has no script" : "This video has only one script");
            return;
        }

        PickScript(item, item.Versions[(item.VersionIndex + 1) % item.Versions.Count]);
    }

    /// <summary>Links scripts the user chooses to every video of this name.</summary>
    private async Task AddAlternatesAsync(PlayerItem item) {
        using var dialog = new OpenFileDialog {
            Title = $"Alternate Scripts for {item.Name}",
            Filter = "Funscripts (*.funscript)|*.funscript",
            Multiselect = true,
            InitialDirectory = Path.GetDirectoryName(item.Scene?.MainScriptPath ?? item.VideoPath)
        };

        if (dialog.ShowDialog(this) == DialogResult.OK) await AddAlternatesAsync(item, dialog.FileNames);
    }

    private async Task AddAlternatesAsync(PlayerItem item, IReadOnlyList<string> scripts) {
        List<string> axisFiles = [.. scripts.Where(ScriptMatcher.IsAxisFileOfAnother)];
        List<string> added = [.. scripts.Except(axisFiles).Where(script => !item.Versions.Any(version => version.IsFor(script)) && Settings.AddAlternate(item.Name, script))];

        if (added.Count > 0) {
            _saveSettings();

            List<ScriptVersion> versions = await Task.Run(() => added.Select(script => new ScriptVersion(ScriptMatcher.SceneOf(script), Linked: true)).ToList());
            if (IsDisposed) return;

            // As they are now: a scan may have finished meanwhile, with the new links or without.
            ReplaceItems([.. ItemsNamed(item.Name).Select(video => PlayerLibrary.WithVersions(video,
                [.. video.Versions, .. versions.Where(version => !video.Versions.Any(known => known.IsFor(version.Key)))], Settings))]);
            RescanIfScanning();
        }

        if (axisFiles.Count > 0) {
            MessageBox.Show(this,
                "These are axis files of another script. Choose the main script instead, and its axis files come with it:\n\n" + string.Join("\n", axisFiles.Select(Path.GetFileName)),
                "Alternate Scripts", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        ShowMessage(added.Count == 0 ? "No new scripts added" : $"Added {added.Count} script{(added.Count == 1 ? "" : "s")} for {item.Name}. V switches between them");
    }

    private void RemoveAlternate(PlayerItem item, ScriptVersion version) {
        Settings.RemoveAlternate(item.Name, version.Key);

        List<PlayerItem> videos = ItemsNamed(item.Name);
        foreach (PlayerItem video in videos) {
            if (version.IsFor(Settings.ScriptChoices.GetValueOrDefault(video.VideoPath))) Settings.ScriptChoices.Remove(video.VideoPath);
        }

        _saveSettings();
        ReplaceItems([.. videos.Select(video => PlayerLibrary.WithVersions(video, [.. video.Versions.Where(known => !(known.Linked && known.IsFor(version.Key)))], Settings))]);
        RescanIfScanning();
        ShowMessage($"Removed {LabelOf(item, version)}. The file is still there");
    }

    private List<PlayerItem> ItemsNamed(string name) => [.. _items.Where(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))];

    /// <summary>A scan under way started from the links as they were, and would undo the change.</summary>
    private void RescanIfScanning() {
        if (_scanStatus is not null) _ = ScanAsync(full: false);
    }

    /// <summary>Picks up scripts linked elsewhere in the app.</summary>
    public void AlternatesChanged() {
        if (_items.Count > 0) _ = ScanAsync(full: false);
    }

    /// <summary>Swaps in new versions of these videos, and switches script if the one playing has another now.</summary>
    private void ReplaceItems(IReadOnlyList<PlayerItem> changed) {
        foreach (PlayerItem item in changed) {
            int index = _items.FindIndex(known => SamePath(known, item));
            if (index >= 0) _items[index] = item;
            if (_current is { } current && SamePath(current, item)) SetCurrent(item);
        }

        FillList();
        RereadDetails(changed);
    }

    /// <summary>The video playing, as a scan or a pick has made it, with its script if that is another one now.</summary>
    private void SetCurrent(PlayerItem item) {
        string? before = _current?.ScriptKey;
        _current = item;
        UpdateScriptButton();

        if (!string.Equals(before, item.ScriptKey, StringComparison.OrdinalIgnoreCase)) ShowScriptOf(item);
    }

    /// <summary>The axis counts of videos whose script changed.</summary>
    private void RereadDetails(IReadOnlyList<PlayerItem> items) {
        IReadOnlyDictionary<string, FileStamp>? listed = _files;
        IMediaProbe probe = new FFprobe(ProcessRunner.Default, MergeOptions.FromSettings(_settings()).FfprobePath);
        CancellationToken closing = _closing.Token;

        _ = Task.Run(async () => {
            try {
                foreach (PlayerItem item in items) {
                    string stamp = PlayerDetailsCache.StampOf(item, listed);
                    VideoDetails details = _detailsCache.Get(item, stamp)
                        ?? await PlayerDetailsCache.ReadAsync(item, probe, closing, _detailsCache.KnownDuration(item, stamp));

                    _detailsCache.Set(item, stamp, details);
                    _details[item.VideoPath] = details;
                    _detailsDirty = true;
                }
            } catch (OperationCanceledException) {
                // The window is closing.
            } catch (Exception ex) {
                // The list keeps the count it had.
                CrashLog.Write("Reading details of a video", ex);
            }
        });
    }
}
