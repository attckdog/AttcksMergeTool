using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>One of the scripts a video can be played with.</summary>
/// <param name="Linked">Whether it was linked to the video by hand, rather than found by its name.</param>
public sealed record ScriptVersion(SceneScripts Scene, bool Linked)
{
    /// <summary>The file that stands for it: the main script, or the first axis file when there is none.</summary>
    public string Key => KeyOf(Scene) ?? string.Empty;

    public bool IsFor(string? script) => string.Equals(Key, script, StringComparison.OrdinalIgnoreCase);

    internal static string? KeyOf(SceneScripts? scene) => scene?.MainScriptPath ?? scene?.SiblingScriptPaths.FirstOrDefault();
}

/// <summary>One video the player can play, and its scripts if any were found.</summary>
/// <param name="Scene">The script in use: the one picked, or else the first of <see cref="Versions"/>.</param>
public sealed record PlayerItem(string VideoPath, SceneScripts? Scene)
{
    public string Name => Path.GetFileNameWithoutExtension(VideoPath);

    /// <summary>Every script there is to pick from, the default first.</summary>
    public IReadOnlyList<ScriptVersion> Versions { get; init; } = [];

    /// <summary>The <see cref="ScriptVersion.Key"/> of the script in use, or null without one.</summary>
    public string? ScriptKey => ScriptVersion.KeyOf(Scene);

    /// <summary>
    /// What tells <paramref name="version"/> from the video's others: "Default", what its name
    /// adds to the video's, or its whole name, and then its author when known.
    /// </summary>
    public string LabelOf(ScriptVersion version, string? author = null) {
        string name = version.Scene.Name;
        bool sameName = string.Equals(name, Name, StringComparison.OrdinalIgnoreCase);

        string label = sameName
            ? version == Versions.FirstOrDefault() ? "Default" : $"In {Path.GetFileName(Path.GetDirectoryName(version.Key))}"
            : name.StartsWith(Name + ".", StringComparison.OrdinalIgnoreCase) ? name[(Name.Length + 1)..] : name;

        return string.IsNullOrWhiteSpace(author) ? label : $"{label}, by {author}";
    }

    /// <summary>Where <see cref="Scene"/> is in <see cref="Versions"/>, or -1.</summary>
    public int VersionIndex => Versions.ToList().FindIndex(version => version.Scene == Scene);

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

        Dictionary<string, List<SceneScripts>> scenes = ScriptMatcher.MatchAll(scripts, videos,
            path => files.GetValueOrDefault(path)?.Length ?? 0);
        ILookup<string, SceneScripts> linked = LinkedScripts(settings, scripts);

        List<PlayerItem> items = [.. videos
            .Select(video => ItemFor(video, scenes.GetValueOrDefault(video) ?? [], linked[Path.GetFileNameWithoutExtension(video)], settings))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.VideoPath, StringComparer.OrdinalIgnoreCase)];

        return new PlayerLibraryScan(items, missing, files);
    }

    private static PlayerItem ItemFor(string video, List<SceneScripts> named, IEnumerable<SceneScripts> linked, PlayerSettings settings) {
        List<ScriptVersion> versions = [.. named.Select(scene => new ScriptVersion(scene, Linked: false))];

        foreach (SceneScripts scene in linked) {
            if (!versions.Any(version => version.IsFor(scene.MainScriptPath))) versions.Add(new ScriptVersion(scene, Linked: true));
        }

        return WithVersions(new PlayerItem(video, null), versions, settings);
    }

    /// <summary><paramref name="item"/> with these scripts to pick from, and the one picked in the settings in use.</summary>
    public static PlayerItem WithVersions(PlayerItem item, IReadOnlyList<ScriptVersion> versions, PlayerSettings settings) {
        // A script picked before that has gone since gives way to the default.
        ScriptVersion? picked = settings.ScriptChoices.GetValueOrDefault(item.VideoPath) is { } choice
            ? versions.FirstOrDefault(version => version.IsFor(choice))
            : null;

        return item with { Scene = (picked ?? versions.FirstOrDefault())?.Scene, Versions = versions };
    }

    /// <summary>
    /// The scripts in the video's own folder that go when it is deleted: every version named for
    /// it, except one that is also linked to another video, which still needs it.
    /// </summary>
    public static IReadOnlyList<string> ScriptsDeletedWith(PlayerItem item, IReadOnlyCollection<ScriptAlternate> alternates) {
        string? folder = Path.GetDirectoryName(item.VideoPath);

        return [.. item.Versions
            .Where(version => !version.Linked && !alternates.Any(link => version.IsFor(link.Script) && !string.Equals(link.Video, item.Name, StringComparison.OrdinalIgnoreCase)))
            .SelectMany(version => version.Scene.SiblingScriptPaths.Prepend(version.Scene.MainScriptPath).OfType<string>())
            .Where(script => string.Equals(Path.GetDirectoryName(script), folder, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The scripts linked by hand that are there now, with their axis files, by video name.</summary>
    private static ILookup<string, SceneScripts> LinkedScripts(PlayerSettings settings, HashSet<string> listed) {
        var found = new List<(string Video, SceneScripts Scene)>();
        ILookup<string?, string>? byFolder = null;

        foreach (ScriptAlternate alternate in settings.Alternates) {
            if (listed.Contains(alternate.Script)) {
                byFolder ??= listed.ToLookup(Path.GetDirectoryName, StringComparer.OrdinalIgnoreCase);
                found.Add((alternate.Video, ScriptMatcher.SceneOf(alternate.Script, byFolder[Path.GetDirectoryName(alternate.Script)])));
            } else if (File.Exists(alternate.Script)) {
                // Outside the player's folders.
                found.Add((alternate.Video, ScriptMatcher.SceneOf(alternate.Script)));
            }
        }

        return found.ToLookup(entry => entry.Video, entry => entry.Scene, StringComparer.OrdinalIgnoreCase);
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
