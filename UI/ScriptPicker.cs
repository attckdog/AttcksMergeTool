using System.Collections.Concurrent;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>Picking between a video's scripts, and linking and unlinking others, for the library and the player alike.</summary>
/// <param name="owner">The view the dialogs open over.</param>
/// <param name="say">Tells the user what was done.</param>
internal sealed class ScriptPicker(VideoLibrary library, Control owner, Action<string> say)
{
    /// <summary>Who made each script, as far as they have been read, by path; empty when it does not say.</summary>
    private readonly ConcurrentDictionary<string, string> _authors = new(StringComparer.OrdinalIgnoreCase);

    public string LabelOf(PlayerItem item, ScriptVersion version) => item.LabelOf(version, _authors.GetValueOrDefault(version.Key));

    /// <summary>Every script of <paramref name="item"/> to pick from, then adding and removing links.</summary>
    public void FillMenu(ToolStripItemCollection items, PlayerItem item) {
        items.Clear();

        foreach (ScriptVersion version in item.Versions) {
            // An & in a name would underline the letter after it.
            var pick = new ToolStripMenuItem(Escaped(LabelOf(item, version))) {
                Checked = version.Scene == item.Scene,
                ToolTipText = version.Key
            };
            pick.Click += (_, _) => Pick(item, version);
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
            entry.Click += (_, _) => {
                library.RemoveAlternate(item, version);
                say($"Removed {LabelOf(item, version)}. The file is still there");
            };
            remove.DropDownItems.Add(entry);
        }
        items.Add(remove);
    }

    public static string Escaped(string text) => text.Replace("&", "&&");

    private async Task NameAuthorAsync(ToolStripMenuItem entry, PlayerItem item, ScriptVersion version) {
        await ReadAuthorAsync(version);
        if (!owner.IsDisposed && !entry.IsDisposed) entry.Text = Escaped(LabelOf(item, version));
    }

    private async Task ReadAuthorAsync(ScriptVersion version) {
        if (_authors.ContainsKey(version.Key)) return;

        SceneCredits credits = await Task.Run(() => SceneCreditsReader.ReadAsync(version.Scene.Name, version.Scene with { SiblingScriptPaths = [] }));
        _authors[version.Key] = string.Join(", ", credits.Creators);
    }

    /// <summary>Reads the authors ahead of the menu being opened, or the script key pressed.</summary>
    public async Task ReadAuthorsAsync(PlayerItem item) {
        if (item.Versions.Count < 2) return;

        foreach (ScriptVersion version in item.Versions) await ReadAuthorAsync(version);
    }

    private void Pick(PlayerItem item, ScriptVersion version) {
        library.PickScript(item, version);
        say($"Script: {LabelOf(item, version)}");
    }

    public void Next(PlayerItem item) {
        if (item.Versions.Count < 2) {
            say(item.Versions.Count == 0 ? "This video has no script" : "This video has only one script");
            return;
        }

        Pick(item, item.Versions[(item.VersionIndex + 1) % item.Versions.Count]);
    }

    /// <summary>Links scripts the user chooses to every video of this name.</summary>
    private async Task AddAlternatesAsync(PlayerItem item) {
        using var dialog = new OpenFileDialog {
            Title = $"Alternate Scripts for {item.Name}",
            Filter = "Funscripts (*.funscript)|*.funscript",
            Multiselect = true,
            InitialDirectory = Path.GetDirectoryName(item.Scene?.MainScriptPath ?? item.VideoPath)
        };

        if (dialog.ShowDialog(owner) != DialogResult.OK) return;

        int added = await library.AddAlternatesAsync(item, dialog.FileNames);
        if (owner.IsDisposed) return;

        List<string> axisFiles = [.. dialog.FileNames.Where(ScriptMatcher.IsAxisFileOfAnother)];

        if (axisFiles.Count > 0) {
            MessageBox.Show(owner,
                "These are axis files of another script. Choose the main script instead, and its axis files come with it:\n\n" + string.Join("\n", axisFiles.Select(Path.GetFileName)),
                "Alternate Scripts", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        say(added == 0 ? "No new scripts added" : $"Added {added} script{(added == 1 ? "" : "s")} for {item.Name}. V switches between them");
    }
}
