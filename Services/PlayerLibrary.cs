using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>One video the player can play, and its scripts if any were found.</summary>
public sealed record PlayerItem(string VideoPath, SceneScripts? Scene)
{
    public string Name => Path.GetFileNameWithoutExtension(VideoPath);

    /// <summary>
    /// "Multi" with a per-axis file for a movement axis, "Yes" with a main script only, "-"
    /// with none. Other versions of the script, such as <c>Scene.easy.funscript</c>, and
    /// vibration or valve tracks do not make a video multi-axis.
    /// </summary>
    /// <remarks>Axes embedded in the main script are only seen once it is opened.</remarks>
    public string ScriptLabel => Scene switch {
        null => "-",
        _ when MotionAxisFiles > 0 => "Multi",
        _ => "Yes"
    };

    /// <summary>How many of the per-axis files are for movement axes; see <see cref="FunscriptAxisMap.IsExtraMotionAxis"/>.</summary>
    public int MotionAxisFiles => Scene is not { } scene
        ? 0
        : scene.SiblingScriptPaths
            .Select(path => FunscriptAxisMap.Resolve(SceneScriptIndex.AxisAliasOf(scene, path), SceneScriptIndex.AxisAliasOf(scene, path)))
            .Where(FunscriptAxisMap.IsExtraMotionAxis)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
}

/// <summary>What the player found across its folders.</summary>
/// <param name="Files">The size and write time of every video and script found, as listed, so callers need not ask the disk again.</param>
public sealed record PlayerLibraryScan(
    IReadOnlyList<PlayerItem> Items,
    IReadOnlyList<string> MissingFolders,
    IReadOnlyDictionary<string, FileStamp>? Files = null);

/// <summary>Finds the player's videos and pairs each with its funscripts, across every folder it is given.</summary>
public static class PlayerLibrary
{
    /// <summary>Lists every folder from scratch, remembering nothing.</summary>
    public static PlayerLibraryScan Scan(PlayerSettings settings, IReadOnlyCollection<string>? videoExtensions = null) =>
        Refresh(LibraryIndex.InMemory(videoExtensions), settings, full: true);

    /// <summary>
    /// The library as <paramref name="index"/> last saw it, without touching the disk, or null
    /// when one of the folders has never been listed and the answer would be missing it.
    /// </summary>
    public static PlayerLibraryScan? Read(LibraryIndex index, PlayerSettings settings) {
        if (!Roots(settings).All(index.Covers)) return null;

        return Build(index, settings, missing: []);
    }

    /// <summary>
    /// Brings <paramref name="index"/> up to date and builds the library from it. Only folders
    /// whose time moved are listed, unless <paramref name="full"/> asks for all of them.
    /// </summary>
    public static PlayerLibraryScan Refresh(LibraryIndex index, PlayerSettings settings, bool full = false, CancellationToken cancellationToken = default) {
        List<string> unusable = [];
        List<string> roots = [];

        foreach (string folder in Roots(settings, unusable)) roots.Add(folder);

        List<string> missing = index.Refresh(roots, settings.IncludeSubfolders, full, cancellationToken);

        // Report them as the user wrote them.
        var missingFull = new HashSet<string>(missing, StringComparer.OrdinalIgnoreCase);
        List<string> reported = [.. unusable, .. settings.VideoFolders.Concat(settings.ScriptFolders)
            .Where(folder => TryFull(folder) is { } path && missingFull.Contains(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

        return Build(index, settings, reported, missingFull);
    }

    private static PlayerLibraryScan Build(LibraryIndex index, PlayerSettings settings, List<string> missing, HashSet<string>? skip = null) {
        var files = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        var videos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Take(string folder, bool withVideos) {
            if (TryFull(folder) is not { } full || skip?.Contains(full) == true) return;

            foreach ((string path, FileStamp stamp) in index.Read(full, settings.IncludeSubfolders)) {
                bool script = Path.GetExtension(path).Equals(MediaFileScanner.FunscriptExtension, StringComparison.OrdinalIgnoreCase);

                // Scripts beside the videos are always found.
                if (script) {
                    scripts.Add(path);
                } else if (withVideos) {
                    videos.Add(path);
                } else {
                    continue;
                }

                files[path] = stamp;
            }
        }

        foreach (string folder in settings.VideoFolders) Take(folder, withVideos: true);
        foreach (string folder in settings.ScriptFolders) Take(folder, withVideos: false);

        Dictionary<string, SceneScripts> scenes = ScriptMatcher.Match(scripts, videos);

        List<PlayerItem> items = [.. videos
            .Select(video => new PlayerItem(video, scenes.GetValueOrDefault(video)))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.VideoPath, StringComparer.OrdinalIgnoreCase)];

        return new PlayerLibraryScan(items, missing, files);
    }

    /// <summary>Every folder the player looks in, as full paths; any that cannot be a path go to <paramref name="unusable"/>.</summary>
    private static IEnumerable<string> Roots(PlayerSettings settings, List<string>? unusable = null) {
        foreach (string folder in settings.VideoFolders.Concat(settings.ScriptFolders)) {
            if (TryFull(folder) is { } full) {
                yield return full;
            } else {
                unusable?.Add(folder);
            }
        }
    }

    private static string? TryFull(string folder) {
        try {
            return string.IsNullOrWhiteSpace(folder) ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) {
            return null;
        }
    }
}
