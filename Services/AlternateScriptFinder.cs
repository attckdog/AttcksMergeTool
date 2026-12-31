using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// Finds scripts that look like another version of a script a video already has, such as one
/// by another author, so they can be offered as alternates in the player.
/// </summary>
public static class AlternateScriptFinder
{
    public const int SuggestionsPerVideo = 5;

    /// <param name="known">The alternates there are already, which are not suggested again.</param>
    public static NameFixPlan Find(
        ScriptNameFixSettings settings,
        IReadOnlyCollection<ScriptAlternate> known,
        IReadOnlyCollection<string>? videoExtensions = null,
        CancellationToken cancellationToken = default) {
        (PlayerLibraryScan scan, Func<string, bool> skipped) = ScriptNameFixer.Scan(settings, videoExtensions, cancellationToken);

        List<ScriptedVideo> videos = [.. scan.Items
            .Where(item => item.Scene is not null && !skipped(item.VideoPath))
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ScriptedVideo(group.Key, [.. group.Select(item => item.VideoPath)],
                [.. group.SelectMany(item => item.Versions).Select(version => version.Scene.MainScriptPath).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)],
                ScriptNameFixer.Words.Of(group.Key)))];

        List<ScriptNameFixer.OrphanScript> scripts = [
            .. ScriptNameFixer.Orphans(ScriptNameFixer.FreeScripts(scan, skipped, [])),
            .. ScriptNameFixer.ScriptsInUse(scan).Where(script => !skipped(script.MainPath))
        ];

        var assigned = known.Select(alternate => (alternate.Video.ToUpperInvariant(), alternate.Script.ToUpperInvariant())).ToHashSet();
        var found = new List<(ScriptedVideo Video, NameFixCandidate Candidate)>();
        WordIndex index = new(videos);

        foreach (ScriptNameFixer.OrphanScript script in scripts) {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (ScriptedVideo video in index.Near(script.Words)) {
                if (string.Equals(script.UsedBy, video.Name, StringComparison.OrdinalIgnoreCase)) continue;
                if (assigned.Contains((video.Name.ToUpperInvariant(), script.MainPath.ToUpperInvariant()))) continue;
                if (ScriptNameFixer.Compare(video.Words, script.Words) is not { Score: >= ScriptNameFixer.MinimumScore } match) continue;

                // One another video uses is likelier to be another scene of a series than another version.
                if (script.UsedBy is not null && match.Kind == NameMatchKind.Similar) continue;

                // A copy of a script the video has already is no alternative to it.
                if (scan.Files?.GetValueOrDefault(script.MainPath) is { } stamp
                    && video.Scripts.Any(own => scan.Files.GetValueOrDefault(own)?.Length == stamp.Length)) continue;

                found.Add((video, new NameFixCandidate(
                    video.Name, video.Paths, script.MainPath, [.. script.Companions.Prepend(script.MainPath).Select(path => (path, path))],
                    match.Kind, match.Score, Conflict: null) { IsAlternate = true, UsedBy = script.UsedBy, CurrentScripts = video.Scripts }));
            }
        }

        return new NameFixPlan(
            [.. found
                .GroupBy(entry => entry.Video)
                .OrderBy(group => group.Key.Name, StringComparer.OrdinalIgnoreCase)
                .SelectMany(group => group.Select(entry => entry.Candidate)
                    .OrderBy(candidate => candidate.UsedBy is not null)
                    .ThenByDescending(candidate => candidate.Score)
                    .ThenBy(candidate => candidate.ScriptPath, StringComparer.OrdinalIgnoreCase)
                    .Take(SuggestionsPerVideo))],
            UnscriptedNames: 0, scan.MissingFolders, Warnings: []);
    }

    private sealed record ScriptedVideo(string Name, IReadOnlyList<string> Paths, IReadOnlyList<string> Scripts, ScriptNameFixer.Words Words);

    /// <summary>
    /// The videos by the words in their names. Comparing every script with every video takes
    /// minutes in a library of thousands; this picks out the few worth comparing.
    /// </summary>
    private sealed class WordIndex
    {
        private readonly Dictionary<string, List<(int Video, int Count)>> _byWord = [];
        private readonly IReadOnlyList<ScriptedVideo> _videos;
        private readonly int[] _lengths;

        public WordIndex(IReadOnlyList<ScriptedVideo> videos) {
            _videos = videos;
            _lengths = [.. videos.Select(video => Length(Significant(video.Words)))];

            for (int i = 0; i < videos.Count; i++) {
                foreach (IGrouping<string, string> word in Significant(videos[i].Words).GroupBy(word => word)) {
                    if (!_byWord.TryGetValue(word.Key, out List<(int, int)>? list)) _byWord[word.Key] = list = [];
                    list.Add((i, word.Count()));
                }
            }
        }

        /// <summary>The videos sharing enough of the name to match: three quarters of both, or all of the shorter.</summary>
        public IEnumerable<ScriptedVideo> Near(ScriptNameFixer.Words words) {
            IReadOnlyList<string> significant = Significant(words);
            int length = Length(significant);
            var shared = new Dictionary<int, int>();

            foreach (IGrouping<string, string> word in significant.GroupBy(word => word)) {
                foreach ((int video, int count) in _byWord.GetValueOrDefault(word.Key) ?? []) {
                    shared[video] = shared.GetValueOrDefault(video) + (word.Key.Length * Math.Min(count, word.Count()));
                }
            }

            return shared
                .Where(entry => entry.Value * 200 >= 74 * (length + _lengths[entry.Key]) || entry.Value >= Math.Min(length, _lengths[entry.Key]))
                .Select(entry => _videos[entry.Key]);
        }

        private static IReadOnlyList<string> Significant(ScriptNameFixer.Words words) => words.Core.Count > 0 ? words.Core : words.All;

        private static int Length(IReadOnlyList<string> words) => words.Sum(word => word.Length);
    }
}
