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

    public string ScriptName => Path.GetFileNameWithoutExtension(ScriptPath);

    public string Reason => Kind switch {
        NameMatchKind.Punctuation => "Punctuation only",
        NameMatchKind.Tags => "Tags only",
        NameMatchKind.Extended => $"Longer ({Score}%)",
        _ => $"Similar ({Score}%)"
    };

    /// <summary>What applying it does, for the list.</summary>
    public string Action => IsCopy ? "Copy" : "Rename";
}

/// <param name="Candidates">Best first for each video, videos in name order.</param>
/// <param name="UnscriptedNames">How many video names have no script.</param>
/// <param name="MissingFolders">Folders that do not exist.</param>
public sealed record NameFixPlan(IReadOnlyList<NameFixCandidate> Candidates, int UnscriptedNames, IReadOnlyList<string> MissingFolders)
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
    public const string LogFileName = "script-renames.csv";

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
        "surge", "sway", "twist", "roll", "pitch", "stroke", "valve", "suck", "suckmanual", "vib", "vibe", "lube", "pump",
        "L0", "L1", "L2", "R0", "R1", "R2", "V0", "V1", "A0", "A1", "A2"
    };

    /// <summary>Looks through the folders for scripts to rename.</summary>
    public static NameFixPlan Find(ScriptNameFixSettings settings, IReadOnlyCollection<string>? videoExtensions = null, CancellationToken cancellationToken = default) {
        var library = new PlayerSettings {
            VideoFolders = [.. settings.VideoFolders],
            ScriptFolders = [.. settings.ScriptFolders],
            IncludeSubfolders = settings.IncludeSubfolders
        };

        PlayerLibraryScan scan = PlayerLibrary.Refresh(LibraryIndex.InMemory(videoExtensions), library, full: true, cancellationToken);
        List<string> skip = [.. settings.SkipFolders.Select(FolderPrefix).OfType<string>()];

        bool Skipped(string path) => skip.Any(prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

        // Every script some video already uses, wherever that video is: renaming one would
        // take it from its video.
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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

        List<string> free = [.. (scan.Files?.Keys ?? []).Where(path => IsScript(path) && !used.Contains(path) && !Skipped(path))];
        List<OrphanScript> orphans = Orphans(free);

        // Scripts in use, for videos that are the same apart from tags: another encode of a
        // scripted video, say. Those are copied, never renamed, so the first video keeps them.
        List<OrphanScript> inUse = [.. scan.Items
            .Where(item => item.Scene?.MainScriptPath is not null)
            .DistinctBy(item => item.Scene!.MainScriptPath, StringComparer.OrdinalIgnoreCase)
            .Select(item => new OrphanScript(item.Scene!.MainScriptPath!, item.Scene.SiblingScriptPaths, Words.Of(item.Name), item.Name))];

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

        return new NameFixPlan(candidates, unscripted.Count, scan.MissingFolders);
    }

    /// <summary>
    /// Renames the scripts of each candidate to its video's name, and appends every rename to
    /// <paramref name="logPath"/> so it can be undone by hand. A candidate whose new names are
    /// taken is skipped whole, so a script is never split from its axis files.
    /// </summary>
    public static NameFixResult Apply(IEnumerable<NameFixCandidate> candidates, string? logPath) {
        var failures = new List<string>();
        var log = new StringBuilder();
        int scripts = 0, files = 0;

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

            string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            foreach ((string from, string to) in done) log.AppendLine($"{time},{Csv(from)},{Csv(to)}");
        }

        if (logPath is not null && log.Length > 0) {
            try {
                bool exists = File.Exists(logPath);
                File.AppendAllText(logPath, (exists ? string.Empty : "Time,From,To" + Environment.NewLine) + log, Encoding.UTF8);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                failures.Add($"The renames were made but could not be written to {logPath}: {ex.Message}");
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
    private sealed record OrphanScript(string MainPath, IReadOnlyList<string> Companions, Words Words, string? UsedBy = null);

    /// <summary>
    /// The free scripts as scenes: each main script with the files named for it in its folder,
    /// such as "Scene.roll.funscript". A companion with no main script of its own is left out:
    /// on its own it is only one axis, and the rename would leave the rest behind.
    /// </summary>
    private static List<OrphanScript> Orphans(List<string> free) {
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

    private static bool IsCompanion(string name) {
        int dot = name.LastIndexOf('.');
        return dot > 0 && CompanionSuffixes.Contains(name[(dot + 1)..]);
    }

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

    private static bool IsScript(string path) =>
        Path.GetExtension(path).Equals(MediaFileScanner.FunscriptExtension, StringComparison.OrdinalIgnoreCase);

    private static string? FolderPrefix(string folder) {
        try {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            return full + Path.DirectorySeparatorChar;
        } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) {
            return null;
        }
    }

    private static string Csv(string value) =>
        value.Contains('"') || value.Contains(',') ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
