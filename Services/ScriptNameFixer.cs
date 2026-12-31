using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>How a script's name was found to be close to a video's.</summary>
public enum NameMatchKind
{
    /// <summary>The same words, differing only in punctuation, spacing, case or a dash.</summary>
    Punctuation,

    /// <summary>The same once tags such as "1080p", "60fps", "AV1" or "remuxed" are left out.</summary>
    Tags,

    /// <summary>One name is the other with more words on the end, such as "DEMO" or " - XVIDEOS.COM".</summary>
    Extended,

    /// <summary>Most of the words are the same.</summary>
    Similar
}

/// <summary>
/// A script, with the per-axis files that go with it, whose name is close to a video that has
/// no script. Renaming the files to the video's name pairs them.
/// </summary>
/// <param name="VideoName">The video's name, without its extension.</param>
/// <param name="VideoPaths">Every video of that name that has no script; a rename pairs them all.</param>
/// <param name="ScriptPath">The main script.</param>
/// <param name="Renames">Every file to rename, the main script first, and its new path.</param>
/// <param name="Score">0 to 100; higher is closer.</param>
/// <param name="Conflict">Why the rename cannot be made as it stands, or null.</param>
/// <param name="CopyFor">
/// When the script already belongs to another video, that video's name: the files are then
/// copied rather than renamed, so both videos have them.
/// </param>
public sealed record NameFixCandidate(
    string VideoName,
    IReadOnlyList<string> VideoPaths,
    string ScriptPath,
    IReadOnlyList<(string From, string To)> Renames,
    NameMatchKind Kind,
    int Score,
    string? Conflict,
    string? CopyFor = null)
{
    public bool IsCopy => CopyFor is not null;

    /// <summary>
    /// Files that look like part of this script but keep their old names: axis files in another
    /// folder, and files beside it with an ending that is not a known axis.
    /// </summary>
    public IReadOnlyList<string> LeftBehind { get; init; } = [];

    /// <summary>Whether the script is offered as another version for a video that has one, which leaves its files alone.</summary>
    public bool IsAlternate { get; init; }

    /// <summary>For an alternate: another video that uses the script, or null.</summary>
    public string? UsedBy { get; init; }

    /// <summary>For an alternate: the main scripts the video has now.</summary>
    public IReadOnlyList<string> CurrentScripts { get; init; } = [];

    public string ScriptName => Path.GetFileNameWithoutExtension(ScriptPath);

    public string Reason => Kind switch {
        NameMatchKind.Punctuation => "Punctuation only",
        NameMatchKind.Tags => "Tags only",
        NameMatchKind.Extended => $"Longer ({Score}%)",
        _ => $"Similar ({Score}%)"
    };

    /// <summary>What applying it does, for the list.</summary>
    public string Action => IsAlternate ? "Alternate" : IsCopy ? "Copy" : "Rename";
}

/// <param name="Candidates">Best first for each video, videos in name order.</param>
/// <param name="UnscriptedNames">How many video names have no script.</param>
/// <param name="MissingFolders">Folders that do not exist.</param>
/// <param name="Warnings">Incomplete sets of scripts that no suggestion covers.</param>
public sealed record NameFixPlan(
    IReadOnlyList<NameFixCandidate> Candidates, int UnscriptedNames, IReadOnlyList<string> MissingFolders, IReadOnlyList<string> Warnings)
{
    /// <summary>How many of the unscripted names have at least one suggestion.</summary>
    public int NamesWithSuggestions => Candidates.Select(candidate => candidate.VideoName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
}

public sealed record NameFixResult(int ScriptsRenamed, int FilesRenamed, IReadOnlyList<string> Failures);

/// <summary>
/// Finds funscripts that belong to no video but whose names are close to a video with no
/// script, and renames them to match. Videos are never renamed: other tools and playlists
/// may know them by name, where a script is found by its video's name.
/// </summary>
public static class ScriptNameFixer
{

    /// <summary>The least score worth showing.</summary>
    public const int MinimumScore = 60;

    /// <summary>At most this many suggestions per video.</summary>
    public const int SuggestionsPerVideo = 3;

    /// <summary>
    /// Words that say how a file was encoded or where it came from rather than what it is.
    /// Lowercase, as the words are compared.
    /// </summary>
    private static readonly HashSet<string> TagWords = new(StringComparer.Ordinal) {
        "av1", "hevc", "avc", "h264", "h265", "x264", "x265", "vp9", "10bit", "8bit", "hdr", "sdr",
        "remux", "remuxed", "reencode", "reencoded", "upscaled", "upscale", "upscaler", "interpolated",
        "uhd", "fhd", "hd", "sd", "4k", "5k", "6k", "7k", "8k", "fps", "ai", "svp",
        "flat", "lr", "sbs", "tb", "ou", "3dh", "vr", "mono", "180", "180x180", "190", "200", "360",
        "xvideos", "com", "pornhub", "副本", "copy", "mp4", "mkv", "webm"
    };

    /// <summary>Resolutions and frame rates, such as 1080p, 2160p, 60fps or 1080p60fps.</summary>
    private static readonly Regex TagPattern = new(@"^(\d{3,4}p(\d{2,3}(fps)?)?|\d{2,3}fps|\d{2,3}p)$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Suffixes that mark a per-axis or other companion file of a script rather than a script
    /// of its own, such as "Scene.roll" or "Scene.valve".
    /// </summary>
    private static readonly HashSet<string> CompanionSuffixes = new(StringComparer.OrdinalIgnoreCase) {
        "surge", "sway", "twist", "roll", "pitch", "stroke", "valve", "suck", "suckmanual", "vib", "vibe", "lube", "pump"
    };

    /// <summary>Looks through the folders for scripts to rename.</summary>
    /// <param name="linked">Scripts linked to a video as alternates, which a rename would break the link to.</param>
    public static NameFixPlan Find(
        ScriptNameFixSettings settings, IReadOnlyCollection<string>? videoExtensions = null, CancellationToken cancellationToken = default,
        IEnumerable<string>? linked = null) {
        (PlayerLibraryScan scan, Func<string, bool> Skipped) = Scan(settings, videoExtensions, cancellationToken);

        List<string> free = FreeScripts(scan, Skipped, linked ?? []);
        List<OrphanScript> orphans = Orphans(free);

        // For videos that are the same apart from tags: another encode of a scripted video,
        // say. Those are copied, never renamed, so the first video keeps them.
        List<OrphanScript> inUse = ScriptsInUse(scan);

        var unscripted = scan.Items
            .Where(item => item.Scene is null && !Skipped(item.VideoPath))
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var candidates = new List<NameFixCandidate>();

        foreach (IGrouping<string, PlayerItem> video in unscripted) {
            cancellationToken.ThrowIfCancellationRequested();

            Words videoWords = Words.Of(video.Key);
            List<string> paths = [.. video.Select(item => item.VideoPath)];

            candidates.AddRange(orphans
                .Select(orphan => (orphan, match: Compare(videoWords, orphan.Words)))
                .Where(pair => pair.match is { Score: >= MinimumScore })
                .Concat(inUse
                    .Select(script => (orphan: script, match: Compare(videoWords, script.Words)))
                    .Where(pair => pair.match is { Kind: NameMatchKind.Punctuation or NameMatchKind.Tags }))
                .OrderByDescending(pair => pair.match!.Value.Score)
                .ThenBy(pair => pair.orphan.MainPath, StringComparer.OrdinalIgnoreCase)
                .Take(SuggestionsPerVideo)
                .Select(pair => CandidateFor(video.Key, paths, pair.orphan, pair.match!.Value.Kind, pair.match.Value.Score)));
        }

        ILookup<string, string> strays = StraysByScene(free, orphans);
        candidates = [.. candidates.Select(candidate => candidate.IsCopy ? candidate : candidate with {
            LeftBehind = [.. strays[candidate.ScriptName].Where(path => IsCompanion(Path.GetFileNameWithoutExtension(path))
                || string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(candidate.ScriptPath), StringComparison.OrdinalIgnoreCase))]
        })];

        return new NameFixPlan(candidates, unscripted.Count, scan.MissingFolders, WarningsFor(scan, Skipped, free, orphans, candidates));
    }

    /// <summary>The scripts no video has, by name or by link.</summary>
    internal static List<string> FreeScripts(PlayerLibraryScan scan, Func<string, bool> skipped, IEnumerable<string> linked) {
        // Every script some video already uses, wherever that video is: renaming one would
        // take it from its video.
        var used = new HashSet<string>(linked, StringComparer.OrdinalIgnoreCase);

        foreach (PlayerItem item in scan.Items) {
            if (item.Scene is not { } scene) continue;
            if (scene.MainScriptPath is { } main) used.Add(main);
            used.UnionWith(scene.SiblingScriptPaths);
        }

        // Every other file that is named for a video at all, an alternative version such as
        // "Scene.easy" included, is spoken for too.
        Dictionary<string, List<(string Path, string? Axis)>> named = ScriptMatcher.Group(
            scan.Files?.Keys.Where(IsScript) ?? [], scan.Items.Select(item => item.VideoPath));
        foreach (List<(string Path, string? Axis)> group in named.Values) used.UnionWith(group.Select(script => script.Path));

        return [.. (scan.Files?.Keys ?? []).Where(path => IsScript(path) && !used.Contains(path) && !skipped(path))];
    }

    /// <summary>The script each video uses.</summary>
    internal static List<OrphanScript> ScriptsInUse(PlayerLibraryScan scan) => [.. scan.Items
        .Where(item => item.Scene?.MainScriptPath is not null)
        .DistinctBy(item => item.Scene!.MainScriptPath, StringComparer.OrdinalIgnoreCase)
        .Select(item => new OrphanScript(item.Scene!.MainScriptPath!, item.Scene.SiblingScriptPaths, Words.Of(item.Name), item.Name))];

    /// <summary>Everything in the tool's folders, and whether a path is in one of those to skip.</summary>
    internal static (PlayerLibraryScan Scan, Func<string, bool> Skipped) Scan(
        ScriptNameFixSettings settings, IReadOnlyCollection<string>? videoExtensions, CancellationToken cancellationToken, IEnumerable<ScriptAlternate>? alternates = null) {
        var library = new PlayerSettings {
            VideoFolders = [.. settings.VideoFolders],
            ScriptFolders = [.. settings.ScriptFolders],
            IncludeSubfolders = settings.IncludeSubfolders,
            Alternates = [.. alternates ?? []]
        };

        PlayerLibraryScan scan = PlayerLibrary.Refresh(LibraryIndex.InMemory(videoExtensions), library, full: true, cancellationToken);
        List<string> skip = [.. settings.SkipFolders.Select(FolderPrefix).OfType<string>()];

        return (scan, path => skip.Any(prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The free scripts that go with no main script as they stand, by each name they could be a file of.</summary>
    private static ILookup<string, string> StraysByScene(List<string> free, List<OrphanScript> orphans) {
        HashSet<string> claimed = orphans.SelectMany(orphan => orphan.Companions).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var strays = new List<(string Scene, string Path)>();

        foreach (string path in free.Where(path => !claimed.Contains(path))) {
            string name = Path.GetFileNameWithoutExtension(path);
            int dot = name.LastIndexOf('.');
            if (dot > 0) strays.Add((name[..dot], path));
        }

        return strays.ToLookup(stray => stray.Scene, stray => stray.Path, StringComparer.OrdinalIgnoreCase);
    }

    private static List<string> WarningsFor(
        PlayerLibraryScan scan, Func<string, bool> skipped, List<string> free, List<OrphanScript> orphans, List<NameFixCandidate> candidates) {
        List<string> warnings = [.. scan.Items
            .Where(item => item.Scene is { MainScriptPath: null } && !skipped(item.VideoPath))
            .Select(item => $"This video has axis files but no main script: {item.VideoPath}")];

        // Those a suggestion would leave behind are shown with it.
        HashSet<string> accounted = orphans.SelectMany(orphan => orphan.Companions)
            .Concat(candidates.SelectMany(candidate => candidate.LeftBehind))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        warnings.AddRange(free
            .Where(path => IsCompanion(Path.GetFileNameWithoutExtension(path)) && !accounted.Contains(path))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(path => $"This axis file has no main script beside it, and no video of its name: {path}"));

        return warnings;
    }

    /// <summary>
    /// Renames the scripts of each candidate to its video's name, and appends every rename to
    /// <paramref name="run"/>, a folder of <see cref="OperationHistory"/>, so it can be undone. A candidate whose new names are
    /// taken is skipped whole, so a script is never split from its axis files.
    /// </summary>
    public static NameFixResult Apply(IEnumerable<NameFixCandidate> candidates, string? run) {
        var failures = new List<string>();
        int scripts = 0, files = 0, number = 0;

        foreach (NameFixCandidate candidate in candidates) {
            if (ConflictOf(candidate.Renames) is { } conflict) {
                failures.Add($"{candidate.ScriptName}: {conflict}");
                continue;
            }

            var done = new List<(string From, string To)>();

            try {
                foreach ((string from, string to) in candidate.Renames) {
                    if (candidate.IsCopy) {
                        File.Copy(from, to);
                    } else {
                        File.Move(from, to);
                    }


                    done.Add((from, to));
                }

                scripts++;
                files += done.Count;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                // Put back what moved, so the script and its axes stay together under one name.
                foreach ((string from, string to) in Enumerable.Reverse(done)) {
                    try {
                        if (candidate.IsCopy) {
                            File.Delete(to);
                        } else {
                            File.Move(to, from);
                        }
                    } catch (Exception undo) when (undo is IOException or UnauthorizedAccessException) {
                        failures.Add($"{to}: could not be renamed back to {Path.GetFileName(from)}: {undo.Message}");
                    }
                }

                failures.Add($"{candidate.ScriptName}: {ex.Message}");
                done.Clear();
            }

            if (run is null || done.Count == 0) continue;

            // One at a time, so that whatever stops the rest, those made are on record.
            try {
                OperationHistory.LogRename(run, ++number, candidate.IsCopy, done);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                failures.Add($"{candidate.ScriptName} was changed, but that could not be written to the history: {ex.Message}");
            }
        }

        return new NameFixResult(scripts, files, failures);
    }

    /// <summary>
    /// How close <paramref name="script"/> is to <paramref name="video"/>, or null when it is
    /// not close at all.
    /// </summary>
    public static (NameMatchKind Kind, int Score)? Compare(Words video, Words script) {
        if (video.All.Count == 0 || script.All.Count == 0) return null;

        if (video.All.SequenceEqual(script.All)) return (NameMatchKind.Punctuation, 100);
        if (video.Core.Count > 0 && video.Core.SequenceEqual(script.Core)) return (NameMatchKind.Tags, 95);

        // "Scene" against "Scene - XVIDEOS.COM", or "Scene 60fps" against "Scene DEMO": one is
        // the start of the other, once tags are left out. A single short word is too little to go on.
        (IReadOnlyList<string> shorter, IReadOnlyList<string> longer) = video.Core.Count <= script.Core.Count
            ? (video.Core, script.Core)
            : (script.Core, video.Core);

        if (shorter.Count > 0 && longer.Take(shorter.Count).SequenceEqual(shorter) && string.Concat(shorter).Length >= 6) {
            int extra = longer.Count - shorter.Count;
            return (NameMatchKind.Extended, Math.Max(MinimumScore, 90 - (5 * extra)));
        }

        int similarity = Similarity(video.Core, script.Core);
        return similarity >= 75 ? (NameMatchKind.Similar, similarity) : null;
    }

    /// <summary>
    /// Everything that is the same or different between the two names, each in a sentence:
    /// where <see cref="Compare"/> gives the one kind that decided the match, this gives them all.
    /// </summary>
    public static IReadOnlyList<string> Factors(string video, string script) {
        Words videoWords = Words.Of(video), scriptWords = Words.Of(script);
        List<string> factors = [];

        List<string> extraInVideo = Without(videoWords.Core, scriptWords.Core);
        List<string> extraInScript = Without(scriptWords.Core, videoWords.Core);

        if (videoWords.All.SequenceEqual(scriptWords.All)) {
            factors.Add("Every word is the same");
        } else if (videoWords.Core.SequenceEqual(scriptWords.Core)) {
            factors.Add("Same title once tags are left out");
        } else if (extraInVideo.Count == 0 && extraInScript.Count == 0) {
            factors.Add("Same words in a different order");
        } else {
            factors.Add($"{Similarity(videoWords.Core, scriptWords.Core)}% of the title's words are shared");
        }

        void AddWords(string caption, List<string> words) {
            if (words.Count > 0) factors.Add($"{caption}: {string.Join(", ", words)}");
        }

        List<string> videoTags = Without(videoWords.All, videoWords.Core), scriptTags = Without(scriptWords.All, scriptWords.Core);
        AddWords("Extra words in the video", extraInVideo);
        AddWords("Extra words in the script", extraInScript);
        AddWords("Tags only in the video", Without(videoTags, scriptTags));
        AddWords("Tags only in the script", Without(scriptTags, videoTags));

        (bool punctuation, bool letterCase) = WritingDiffers(video, script);
        if (punctuation) factors.Add("Punctuation or spacing differs");
        if (letterCase) factors.Add("Upper and lower case differ");

        return factors;
    }

    /// <summary>The words left of <paramref name="words"/> once each of <paramref name="taken"/> is removed once.</summary>
    private static List<string> Without(IEnumerable<string> words, IEnumerable<string> taken) {
        List<string> left = [.. words];
        foreach (string word in taken) left.Remove(word);
        return left;
    }

    /// <summary>
    /// Whether the words both names have are written differently: other characters between two
    /// words that are next to each other in both, or other capitals.
    /// </summary>
    private static (bool Punctuation, bool Case) WritingDiffers(string video, string script) {
        (Dictionary<(string, string), string> videoGaps, Dictionary<string, string> videoSpelling) = Writing(video);
        (Dictionary<(string, string), string> scriptGaps, Dictionary<string, string> scriptSpelling) = Writing(script);

        return (
            videoGaps.Any(gap => scriptGaps.TryGetValue(gap.Key, out string? other) && other != gap.Value),
            videoSpelling.Any(word => scriptSpelling.TryGetValue(word.Key, out string? other) && other != word.Value));
    }

    private static (Dictionary<(string, string), string> Gaps, Dictionary<string, string> Spelling) Writing(string name) {
        var gaps = new Dictionary<(string, string), string>();
        var spelling = new Dictionary<string, string>();
        Match? previous = null;

        foreach (Match word in Regex.Matches(name, @"[\p{L}\p{N}]+")) {
            string key = word.Value.ToLowerInvariant();
            spelling.TryAdd(key, word.Value);

            if (previous is not null) {
                gaps.TryAdd((previous.Value.ToLowerInvariant(), key), name[(previous.Index + previous.Length)..word.Index]);
            }

            previous = word;
        }

        return (gaps, spelling);
    }

    /// <summary>A name broken into words for comparing: <see cref="All"/> of them, and the <see cref="Core"/> without tags.</summary>
    public sealed record Words(IReadOnlyList<string> All, IReadOnlyList<string> Core)
    {
        public static Words Of(string name) {
            // NFKC folds full-width and compatibility characters ("ｼｮﾀ", "１０８０p") into their
            // plain forms, so they compare as the same word.
            string folded = name.Normalize(NormalizationForm.FormKC).ToLowerInvariant();

            List<string> all = [.. Regex.Split(folded, @"[^\p{L}\p{N}]+").Where(word => word.Length > 0)];
            List<string> core = [.. all.Where(word => !TagWords.Contains(word) && !TagPattern.IsMatch(word))];

            return new Words(all, core);
        }
    }

    /// <summary>
    /// The share of words the two names have in common, as a percentage, counted by characters
    /// so a long distinctive word weighs more than "the" or "and".
    /// </summary>
    private static int Similarity(IReadOnlyList<string> a, IReadOnlyList<string> b) {
        if (a.Count == 0 || b.Count == 0) return 0;

        var remaining = b.GroupBy(word => word).ToDictionary(group => group.Key, group => group.Count());
        int shared = 0;

        foreach (string word in a) {
            if (remaining.TryGetValue(word, out int left) && left > 0) {
                remaining[word] = left - 1;
                shared += word.Length;
            }
        }

        int total = a.Sum(word => word.Length) + b.Sum(word => word.Length);
        return (int)Math.Round(200.0 * shared / total);
    }

    /// <param name="UsedBy">The video that already has this script, or null for a free one.</param>
    internal sealed record OrphanScript(string MainPath, IReadOnlyList<string> Companions, Words Words, string? UsedBy = null);

    /// <summary>
    /// The free scripts as scenes: each main script with the files named for it in its folder,
    /// such as "Scene.roll.funscript". A companion with no main script of its own is left out:
    /// on its own it is only one axis, and the rename would leave the rest behind.
    /// </summary>
    internal static List<OrphanScript> Orphans(List<string> free) {
        var mains = free.Where(path => !IsCompanion(Path.GetFileNameWithoutExtension(path))).ToList();
        var byFolder = free.GroupBy(path => Path.GetDirectoryName(path) ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orphans = new List<OrphanScript>();

        // Longest names first, so "Scene.Part2.roll" goes with "Scene.Part2" rather than "Scene".
        foreach (string main in mains.OrderByDescending(path => Path.GetFileNameWithoutExtension(path).Length)) {
            string name = Path.GetFileNameWithoutExtension(main);
            string folder = Path.GetDirectoryName(main) ?? string.Empty;

            List<string> companions = [.. byFolder[folder]
                .Where(path => !claimed.Contains(path) && !string.Equals(path, main, StringComparison.OrdinalIgnoreCase)
                               && Path.GetFileNameWithoutExtension(path).StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)
                               && IsCompanion(Path.GetFileNameWithoutExtension(path)))
                .Order(StringComparer.OrdinalIgnoreCase)];

            claimed.UnionWith(companions);
            orphans.Add(new OrphanScript(main, companions, Words.Of(name)));
        }

        return orphans;
    }

    internal static bool IsCompanion(string name) {
        int dot = name.LastIndexOf('.');
        return dot > 0 && (CompanionSuffixes.Contains(name[(dot + 1)..]) || IsChannelCode(name[(dot + 1)..]));
    }

    /// <summary>Whether this is a TCode channel, such as L1, R0, V2 or A1.</summary>
    internal static bool IsChannelCode(string name) =>
        name.Length == 2 && char.ToUpperInvariant(name[0]) is 'L' or 'R' or 'V' or 'A' && char.IsAsciiDigit(name[1]);

    private static NameFixCandidate CandidateFor(string videoName, List<string> videoPaths, OrphanScript orphan, NameMatchKind kind, int score) {
        // A script in use is named for its video; a sibling may sit in another folder, but
        // each is named for the scene, so the same cut applies to all of them.
        string oldName = Path.GetFileNameWithoutExtension(orphan.MainPath);
        List<(string From, string To)> renames = [];

        foreach (string path in orphan.Companions.Prepend(orphan.MainPath)) {
            string fileName = Path.GetFileName(path);
            string renamed = videoName + fileName[oldName.Length..];
            renames.Add((path, Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, renamed)));
        }

        return new NameFixCandidate(videoName, videoPaths, orphan.MainPath, renames, kind, score, ConflictOf(renames), orphan.UsedBy);
    }

    /// <summary>Why the renames cannot be made: a new name taken already, or one Windows cannot use.</summary>
    private static string? ConflictOf(IReadOnlyList<(string From, string To)> renames) {
        foreach ((string from, string to) in renames) {
            if (Path.GetFileName(to).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return $"{Path.GetFileName(to)} is not a usable file name";

            // A rename that only changes case is fine; anything else must not overwrite a file.
            if (File.Exists(to) && !string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return $"{Path.GetFileName(to)} already exists";
        }

        return null;
    }

    internal static bool IsScript(string path) =>
        Path.GetExtension(path).Equals(MediaFileScanner.FunscriptExtension, StringComparison.OrdinalIgnoreCase);

    private static string? FolderPrefix(string folder) {
        try {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            return full + Path.DirectorySeparatorChar;
        } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) {
            return null;
        }
    }

    internal static string Csv(string value) =>
        value.Contains('"') || value.Contains(',') ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
