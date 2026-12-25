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
    public static Dictionary<string, SceneScripts> Match(IEnumerable<string> scripts, IReadOnlyCollection<string> videos) {
        Dictionary<string, List<(string Path, string? Axis)>> groups = Group(scripts, videos);
        Dictionary<string, HashSet<string>> foldersByName = FoldersByName(videos);
        var scenes = new Dictionary<string, SceneScripts>(StringComparer.OrdinalIgnoreCase);

        foreach (string video in videos) {
            string name = Path.GetFileNameWithoutExtension(video);
            if (groups.GetValueOrDefault(name) is not { Count: > 0 } found) continue;

            List<(string Path, string? Axis)> mine = ScriptsFor(video, found, foldersByName[name]);

            string? main = mine.FirstOrDefault(script => script.Axis is null).Path;

            List<string> siblings = [.. mine
                .Where(script => script.Axis is not null)
                .DistinctBy(script => FunscriptAxisMap.Resolve(script.Axis, script.Axis), StringComparer.OrdinalIgnoreCase)
                .Select(script => script.Path)
                .Order(StringComparer.Ordinal)];

            scenes[video] = new SceneScripts(name, main, siblings);
        }

        return scenes;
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
