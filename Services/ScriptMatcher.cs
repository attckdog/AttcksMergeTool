using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// Pairs videos with funscripts by name, across any number of folders: <c>Scene.funscript</c>
/// is the main script of <c>Scene.mp4</c> and <c>Scene.twist.funscript</c> one of its axes,
/// wherever each of them sits.
/// </summary>
public static class ScriptMatcher
{
    /// <summary>
    /// Every script that belongs to one of <paramref name="videos"/>, keyed by video name,
    /// with the axis alias for a per-axis file and <c>null</c> for a main script.
    /// </summary>
    /// <remarks>
    /// The longest matching video name wins, so with both "My" and "My.Video" present,
    /// "My.Video.funscript" is the main script of the second rather than an axis of the first.
    /// </remarks>
    public static Dictionary<string, List<(string Path, string? Axis)>> Group(
        IEnumerable<string> scripts, IEnumerable<string> videos) {
        var names = new HashSet<string>(
            videos.Select(Path.GetFileNameWithoutExtension).OfType<string>(), StringComparer.OrdinalIgnoreCase);

        var groups = new Dictionary<string, List<(string, string?)>>(StringComparer.OrdinalIgnoreCase);

        foreach (string script in scripts.Order(StringComparer.OrdinalIgnoreCase)) {
            string name = Path.GetFileNameWithoutExtension(script);
            string? owner = null;
            string? axis = null;

            if (names.Contains(name)) {
                owner = name;
            } else {
                foreach (string candidate in names) {
                    if (!name.StartsWith(candidate + ".", StringComparison.OrdinalIgnoreCase)) continue;
                    if (owner is null || candidate.Length > owner.Length) owner = candidate;
                }

                if (owner is not null) axis = name[(owner.Length + 1)..].ToLowerInvariant();
            }

            if (owner is null) continue;

            if (!groups.TryGetValue(owner, out List<(string, string?)>? group)) {
                group = [];
                groups[owner] = group;
            }

            group.Add((script, axis));
        }

        return groups;
    }

    /// <summary>
    /// Each video's scene, keyed by the video's full path: its main script and one file per
    /// extra axis, chosen by <see cref="ScriptsFor"/>.
    /// </summary>
    public static Dictionary<string, SceneScripts> Match(IEnumerable<string> scripts, IReadOnlyCollection<string> videos) =>
        MatchAll(scripts, videos).ToDictionary(entry => entry.Key, entry => entry.Value[0], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every version of the script each video has, the one it uses by default first. Other
    /// versions are named for the video with something added, such as <c>Scene.easy.funscript</c>,
    /// or have the video's own name in another folder.
    /// </summary>
    /// <param name="sizeOf">A script's size, which tells a copy of a script from another version. Asked of the disk when omitted.</param>
    public static Dictionary<string, List<SceneScripts>> MatchAll(
        IEnumerable<string> scripts, IReadOnlyCollection<string> videos, Func<string, long>? sizeOf = null) {
        sizeOf ??= path => new FileInfo(path) is { Exists: true } file ? file.Length : 0;
        Dictionary<string, List<(string Path, string? Axis)>> groups = Group(scripts, videos);
        Dictionary<string, HashSet<string>> foldersByName = FoldersByName(videos);
        var scenes = new Dictionary<string, List<SceneScripts>>(StringComparer.OrdinalIgnoreCase);

        foreach (string video in videos) {
            string name = Path.GetFileNameWithoutExtension(video);
            if (groups.GetValueOrDefault(name) is not { Count: > 0 } found) continue;

            List<(string Path, string? Axis)> mine = ScriptsFor(video, found, foldersByName[name]);

            List<SceneScripts> versions = VersionsOf(name, mine, sizeOf);
            if (versions.Count > 0) scenes[video] = versions;
        }

        return scenes;
    }

    private static List<SceneScripts> VersionsOf(string video, List<(string Path, string? Axis)> scripts, Func<string, long> sizeOf) {
        // "Scene.easy.roll" is the roll of the version "Scene.easy"; "Scene.roll" that of "Scene".
        var parts = scripts.Select(script => {
            string name = Path.GetFileNameWithoutExtension(script.Path);
            bool isAxis = script.Axis is not null && ScriptNameFixer.IsCompanion(name);
            return (script.Path, Version: isAxis ? name[..name.LastIndexOf('.')] : name, Axis: isAxis ? name[(name.LastIndexOf('.') + 1)..] : null);
        });

        var versions = new List<SceneScripts>();

        foreach (var group in parts.GroupBy(part => part.Version, StringComparer.OrdinalIgnoreCase)
                     .OrderByDescending(group => string.Equals(group.Key, video, StringComparison.OrdinalIgnoreCase))
                     .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)) {
            bool isVideos = string.Equals(group.Key, video, StringComparison.OrdinalIgnoreCase);
            string name = isVideos ? video : group.Key;

            // Best placed first; the rest are other versions unless they are only copies.
            List<string> mains = [.. group.Where(part => part.Axis is null).Select(part => part.Path)];
            if (mains.Count > 1) mains = [.. mains.DistinctBy(sizeOf)];

            List<(string Path, string Axis)> axes = [.. group.Where(part => part.Axis is not null).Select(part => (part.Path, part.Axis!))];

            if (mains.Count == 0) {
                // Axes alone still move the device, but only the video's own.
                if (isVideos) versions.Add(new SceneScripts(name, null, OnePerAxis(axes)));
                continue;
            }

            // An axis file beside another version is that version's, not one for the first to borrow.
            var otherFolders = mains.Skip(1).Select(Path.GetDirectoryName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            otherFolders.Remove(Path.GetDirectoryName(mains[0]));

            versions.Add(new SceneScripts(name, mains[0], OnePerAxis(axes.Where(axis => !otherFolders.Contains(Path.GetDirectoryName(axis.Path))))));
            versions.AddRange(mains.Skip(1).Select(main => SceneOf(main, axes.Select(axis => axis.Path))));
        }

        // Stable, so only a set of axes with no main script gives way to a version that has one.
        return [.. versions.OrderBy(version => version.MainScriptPath is null)];
    }

    private static List<string> OnePerAxis(IEnumerable<(string Path, string Axis)> axes) => [.. axes
        .DistinctBy(axis => FunscriptAxisMap.Resolve(axis.Axis, axis.Axis), StringComparer.OrdinalIgnoreCase)
        .Select(axis => axis.Path)
        .Order(StringComparer.Ordinal)];

    /// <summary>Whether <paramref name="script"/> is an axis file with its main script beside it, rather than a script of its own.</summary>
    public static bool IsAxisFileOfAnother(string script) {
        string name = Path.GetFileNameWithoutExtension(script);

        return ScriptNameFixer.IsCompanion(name)
               && File.Exists(Path.Combine(Path.GetDirectoryName(script) ?? string.Empty, name[..name.LastIndexOf('.')] + MediaFileScanner.FunscriptExtension));
    }

    /// <summary>A main script with the axis files named for it in its own folder, whatever video it is for.</summary>
    /// <param name="scripts">The scripts to look among, or null to list its folder.</param>
    public static SceneScripts SceneOf(string main, IEnumerable<string>? scripts = null) {
        string folder = Path.GetDirectoryName(main) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(main);

        return new SceneScripts(name, main, OnePerAxis((scripts ?? MediaFileScanner.FindFunscripts(folder))
            .Where(path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase))
            .Select(path => (Path: path, Name: Path.GetFileNameWithoutExtension(path)))
            .Where(script => script.Name.LastIndexOf('.') == name.Length
                             && script.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)
                             && ScriptNameFixer.IsCompanion(script.Name))
            .Select(script => (script.Path, script.Name[(name.Length + 1)..]))));
    }

    /// <summary>The folders holding a video of each name.</summary>
    public static Dictionary<string, HashSet<string>> FoldersByName(IEnumerable<string> videos) =>
        videos
            .GroupBy(video => Path.GetFileNameWithoutExtension(video), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Select(video => Path.GetDirectoryName(video) ?? string.Empty).ToHashSet(StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Which of the scripts named for <paramref name="video"/> are its own, best first: those
    /// beside it, then those in a folder of their own, such as a funscript folder, then those
    /// beside another video of the same name.
    /// </summary>
    /// <remarks>
    /// Packs often ship variants of one scene under one file name, each in its own folder with
    /// its own script. A variant with a script beside it never takes another variant's files,
    /// not even an axis file it lacks itself. One without, such as a copy kept in a Favorites
    /// folder, still falls back to them.
    /// </remarks>
    /// <param name="found">The scripts named for this video's name, from <see cref="Group"/>.</param>
    /// <param name="videoFolders">The folders of every video of this name, this one's included.</param>
    public static List<(string Path, string? Axis)> ScriptsFor(
        string video, IEnumerable<(string Path, string? Axis)> found, IReadOnlySet<string> videoFolders) {
        string own = Path.GetDirectoryName(video) ?? string.Empty;

        int Rank((string Path, string? Axis) script) {
            string folder = Path.GetDirectoryName(script.Path) ?? string.Empty;
            if (string.Equals(folder, own, StringComparison.OrdinalIgnoreCase)) return 0;
            return videoFolders.Contains(folder) ? 2 : 1;
        }

        // OrderBy is stable, so path order, from Group, decides within a rank.
        List<(string Path, string? Axis)> ranked = [.. found.OrderBy(Rank)];

        return ranked.Any(script => Rank(script) == 0) ? [.. ranked.Where(script => Rank(script) < 2)] : ranked;
    }
}
