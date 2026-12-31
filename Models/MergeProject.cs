using AttcksMergeTool.Services;

namespace AttcksMergeTool.Models;

/// <summary>One video of a <see cref="MergeProject"/> and the scripts that go with it, if any.</summary>
public sealed record MergeProjectScene(string VideoPath, SceneScripts? Scripts);

/// <summary>
/// A merge of chosen videos, wherever each one is, rather than of everything in the input folder.
/// The files are used where they are; nothing is copied or moved.
/// </summary>
/// <remarks>
/// Each video carries its own scripts, so two videos of one name in different folders stay two
/// scenes, which matching by name in an input folder cannot do.
/// </remarks>
public sealed record MergeProject(string Name, IReadOnlyList<MergeProjectScene> Scenes)
{
    /// <summary>The playlist's videos that are in <paramref name="library"/>, in the playlist's order.</summary>
    public static MergeProject FromPlaylist(Playlist playlist, IEnumerable<PlayerItem> library) =>
        new(playlist.Name, [.. playlist.ItemsOf(library).Select(item => new MergeProjectScene(item.VideoPath, item.Scene))]);

    /// <summary>The project's name as a file name, for the merged files.</summary>
    public string OutputName {
        get {
            char[] invalid = Path.GetInvalidFileNameChars();
            string name = string.Concat(Name.Select(c => invalid.Contains(c) ? '_' : c)).Trim().TrimEnd('.', ' ');
            return MergeOptions.NormalizeOutputName(name);
        }
    }

    /// <summary>
    /// The scenes as they are on disk now: videos that have gone are left out, and each one's
    /// scripts are looked for again in the folders they came from, so that an axis file added
    /// since, such as an exported one, is included.
    /// </summary>
    public IReadOnlyList<MergeProjectScene> CurrentScenes(IReadOnlyCollection<string>? videoExtensions = null) {
        List<string> present = [.. Scenes.Select(scene => scene.VideoPath).Where(File.Exists)];

        var folders = new HashSet<string>(
            Scenes
                .SelectMany(scene => (scene.Scripts?.SiblingScriptPaths ?? []).Append(scene.VideoPath).Append(scene.Scripts?.MainScriptPath))
                .Select(Path.GetDirectoryName)
                .OfType<string>(),
            StringComparer.OrdinalIgnoreCase);

        // Every video there, not only the project's: "My.Video.funscript" is an axis of "My"
        // only when there is no video called "My.Video".
        var videos = new HashSet<string>(present, StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(present.Select(Path.GetFileNameWithoutExtension).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        var scripts = new List<string>();

        foreach (string folder in folders) {
            videos.UnionWith(MediaFileScanner.FindVideos(folder, videoExtensions));
            scripts.AddRange(MediaFileScanner.FindFunscripts(folder).Where(path => IsNamedFor(Path.GetFileNameWithoutExtension(path), names)));
        }

        Dictionary<string, SceneScripts> matched = ScriptMatcher.Match(scripts, videos);

        var before = Scenes.DistinctBy(scene => scene.VideoPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(scene => scene.VideoPath, scene => scene.Scripts?.MainScriptPath, StringComparer.OrdinalIgnoreCase);

        return [.. present.Select(video => new MergeProjectScene(video, ScriptsNow(before[video], matched.GetValueOrDefault(video))))];
    }

    /// <summary>The script the scene came with, which may be an alternate picked in the player rather than the video's default.</summary>
    private static SceneScripts? ScriptsNow(string? main, SceneScripts? matched) =>
        main is null || string.Equals(main, matched?.MainScriptPath, StringComparison.OrdinalIgnoreCase) || !File.Exists(main)
            ? matched
            : ScriptMatcher.SceneOf(main);

    /// <summary>Whether a script's name is one of <paramref name="names"/>, or one followed by a dot and an axis.</summary>
    private static bool IsNamedFor(string script, HashSet<string> names) {
        if (names.Contains(script)) return true;

        for (int dot = script.IndexOf('.'); dot >= 0; dot = script.IndexOf('.', dot + 1)) {
            if (names.Contains(script[..dot])) return true;
        }

        return false;
    }
}
