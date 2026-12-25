using System.Text;
using System.Text.Json;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>What scripting a video has, by the funscripts that carry its name.</summary>
public enum ScriptAvailability
{
    /// <summary>A per-axis <c>{video}.{axis}.funscript</c> file, or a main script with embedded axes.</summary>
    MultiAxis,

    /// <summary>A main <c>{video}.funscript</c> and nothing beyond its stroke axis.</summary>
    SingleAxis,

    /// <summary>No funscript of its name in any of the folders searched.</summary>
    NoScript
}

/// <summary>One video and where sorting puts it.</summary>
/// <param name="VideoPath">The video's full path.</param>
/// <param name="Axes">The extra axes found, such as "twist" or "R1", in the order first seen.</param>
/// <param name="Scripts">Every funscript found for the video, wherever it sits.</param>
/// <param name="Companions">The funscripts beside the video that move with it.</param>
/// <param name="Target">Where the video goes, or <c>null</c> when it stays put.</param>
/// <param name="Note">Why it stays put, when it does.</param>
public sealed record VideoSortEntry(
    string VideoPath,
    ScriptAvailability Availability,
    IReadOnlyList<string> Axes,
    IReadOnlyList<string> Scripts,
    IReadOnlyList<string> Companions,
    string? Target,
    string? Note);

/// <summary>What a sort would do, worked out before anything is moved.</summary>
public sealed class VideoSortPlan(string videoRoot, IReadOnlyList<VideoSortEntry> entries, IReadOnlyList<string> missingFolders)
{
    public string VideoRoot { get; } = videoRoot;

    public IReadOnlyList<VideoSortEntry> Entries { get; } = entries;

    /// <summary>Script folders that were asked for but do not exist.</summary>
    public IReadOnlyList<string> MissingScriptFolders { get; } = missingFolders;

    public IEnumerable<VideoSortEntry> Moves => Entries.Where(entry => entry.Target is not null);

    public int MoveCount => Moves.Count();

    public int CountOf(ScriptAvailability availability) => Entries.Count(entry => entry.Availability == availability);
}

/// <summary>What <see cref="VideoScriptSorter.Apply"/> did.</summary>
public sealed record VideoSortResult(int VideosMoved, int ScriptsMoved, IReadOnlyList<string> Failures, string ManifestPath);

/// <summary>
/// Sorts a folder of videos into new folders by whether a multi-axis funscript exists for
/// each one, looking for scripts beside the videos and in any number of other folders.
/// </summary>
/// <remarks>
/// A script belongs to a video by name, exactly as it does for a merge: <c>Scene.funscript</c>
/// is the main script of <c>Scene.mp4</c> and <c>Scene.twist.funscript</c> one of its axes.
/// Scripts beside a video move with it so the pair stays together; scripts kept in a separate
/// library are only read, never moved.
/// </remarks>
public static class VideoScriptSorter
{
    public const string ManifestFileName = "_video_sort_manifest.csv";

    public const string AlreadySortedNote = "already in its folder";
    public const string NoFolderNote = "no folder set for this group";
    public const string NameTakenNote = "a file of that name is already there: ";

    /// <summary>Reads the folders and decides where each video goes. Nothing is moved.</summary>
    public static async Task<VideoSortPlan> PlanAsync(
        VideoSortSettings settings,
        IReadOnlyCollection<string>? videoExtensions = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default) {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.VideoFolder));

        progress?.Report("Finding videos...");

        var videoScan = new InputScan(settings.IncludeVideoSubfolders);
        List<string> videos = MediaFileScanner.FindVideos(root, videoExtensions, videoScan);

        progress?.Report("Finding funscripts...");

        // The videos' own folders are always searched; a script beside its video is the
        // surest pairing there is.
        var scripts = new HashSet<string>(MediaFileScanner.FindFunscripts(root, videoScan), StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();

        foreach (string folder in settings.ScriptFolders) {
            cancellationToken.ThrowIfCancellationRequested();

            string full = Path.GetFullPath(folder);

            if (!Directory.Exists(full)) {
                missing.Add(full);
                continue;
            }

            scripts.UnionWith(MediaFileScanner.FindFunscripts(full, new InputScan(settings.SearchScriptSubfolders)));
        }

        Dictionary<string, List<(string Path, string? Axis)>> byVideo = ScriptMatcher.Group(scripts, videos);
        Dictionary<string, HashSet<string>> foldersByName = ScriptMatcher.FoldersByName(videos);

        string? Folder(string name) => string.IsNullOrWhiteSpace(name) ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(root, name)));

        var targets = new Dictionary<ScriptAvailability, string?> {
            [ScriptAvailability.MultiAxis] = Folder(settings.MultiAxisFolder),
            [ScriptAvailability.SingleAxis] = Folder(settings.SingleAxisFolder),
            [ScriptAvailability.NoScript] = Folder(settings.NoScriptFolder)
        };

        // Paths claimed by earlier entries, so two videos of one name from different
        // subfolders cannot both be moved onto the same file.
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<VideoSortEntry>(videos.Count);

        for (int i = 0; i < videos.Count; i++) {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"Reading scripts... {i + 1:N0} of {videos.Count:N0}");

            string video = videos[i];
            string name = Path.GetFileNameWithoutExtension(video);
            // Only this video's own scripts: a variant of the same name in another folder has its own.
            List<(string Path, string? Axis)> found = byVideo.GetValueOrDefault(name) is { } named
                ? ScriptMatcher.ScriptsFor(video, named, foldersByName[name])
                : [];

            var axes = new List<string>();

            foreach ((string path, string? axis) in found) {
                if (axis is not null) {
                    AddAxis(axes, axis);
                } else {
                    foreach (string embedded in await EmbeddedAxesAsync(path, cancellationToken)) AddAxis(axes, embedded);
                }
            }

            ScriptAvailability availability = axes.Count > 0
                ? ScriptAvailability.MultiAxis
                : found.Count > 0 ? ScriptAvailability.SingleAxis : ScriptAvailability.NoScript;

            string videoFolder = Path.GetDirectoryName(video)!;

            List<string> companions = settings.MoveScriptsWithVideos
                ? [.. found.Select(script => script.Path)
                    .Where(path => string.Equals(Path.GetDirectoryName(path), videoFolder, StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase)]
                : [];

            List<string> allScripts = [.. found.Select(script => script.Path).Order(StringComparer.OrdinalIgnoreCase)];

            (string? target, string? note) = Decide(video, companions, targets[availability], claimed);

            entries.Add(new VideoSortEntry(video, availability, axes, allScripts, companions, target, note));
        }

        return new VideoSortPlan(root, entries, missing);
    }

    /// <summary>
    /// Moves every video the plan places, with its companions, and appends what moved to the
    /// manifest in the video folder so the sort can be undone by hand. A file that cannot be
    /// moved is reported and the rest carry on.
    /// </summary>
    public static VideoSortResult Apply(
        VideoSortPlan plan,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default) {
        List<VideoSortEntry> moves = [.. plan.Moves];
        var moved = new List<(string From, string To)>();
        var failures = new List<string>();
        int videosMoved = 0, scriptsMoved = 0;

        for (int i = 0; i < moves.Count; i++) {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"Moving videos... {i + 1:N0} of {moves.Count:N0}");

            VideoSortEntry entry = moves[i];
            string folder = Path.GetDirectoryName(entry.Target!)!;

            try {
                Directory.CreateDirectory(folder);
                File.Move(entry.VideoPath, entry.Target!);
                moved.Add((entry.VideoPath, entry.Target!));
                videosMoved++;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                failures.Add($"{entry.VideoPath}: {ex.Message}");
                continue;
            }

            foreach (string script in entry.Companions) {
                string target = Path.Combine(folder, Path.GetFileName(script));

                try {
                    File.Move(script, target);
                    moved.Add((script, target));
                    scriptsMoved++;
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    failures.Add($"{script}: {ex.Message}");
                }
            }
        }

        string manifest = Path.Combine(plan.VideoRoot, ManifestFileName);
        if (moved.Count > 0) AppendManifest(manifest, moved);

        return new VideoSortResult(videosMoved, scriptsMoved, failures, manifest);
    }

    /// <summary>
    /// The axes a main script carries inside itself, funscript 2.0 style. Only axes with
    /// keyframes count: an empty one scripts nothing. An unreadable file has none.
    /// </summary>
    private static async Task<IEnumerable<string>> EmbeddedAxesAsync(string path, CancellationToken cancellationToken) {
        Funscript script;

        try {
            script = await ScriptReader.ReadAsync(path, cancellationToken);
        } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            return [];
        }

        return script.Axes is not { Count: > 0 }
            ? []
            : script.Axes
                .Where(axis => axis.Actions is { Count: > 0 })
                .Select(axis => axis.Id ?? "?");
    }

    /// <summary>Adds an axis once, however many files name it, by its canonical code.</summary>
    /// <remarks>
    /// Only movement axes count: a file such as <c>Scene.easy.funscript</c> is another version
    /// of the script, and a vibration track moves nothing, so neither makes a video multi-axis.
    /// </remarks>
    private static void AddAxis(List<string> axes, string axis) {
        if (!FunscriptAxisMap.IsExtraMotionAxis(axis)) return;

        string code = FunscriptAxisMap.Resolve(axis, axis);

        if (!axes.Any(existing => string.Equals(FunscriptAxisMap.Resolve(existing, existing), code, StringComparison.OrdinalIgnoreCase))) {
            axes.Add(axis);
        }
    }

    private static (string? Target, string? Note) Decide(
        string video, IReadOnlyList<string> companions, string? folder, HashSet<string> claimed) {
        if (folder is null) return (null, NoFolderNote);

        if (string.Equals(Path.GetDirectoryName(video), folder, StringComparison.OrdinalIgnoreCase)) {
            return (null, AlreadySortedNote);
        }

        // The video and its scripts go together or not at all, so a pair is never split.
        List<string> targets = [.. companions.Prepend(video).Select(file => Path.Combine(folder, Path.GetFileName(file)))];

        foreach (string target in targets) {
            if (File.Exists(target) || claimed.Contains(target)) return (null, NameTakenNote + Path.GetFileName(target));
        }

        claimed.UnionWith(targets);

        return (targets[0], null);
    }

    private static void AppendManifest(string path, IEnumerable<(string From, string To)> moved) {
        var csv = new StringBuilder();
        if (!File.Exists(path)) csv.Append("moved_at,from,to\r\n");

        string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        foreach ((string from, string to) in moved) {
            csv.Append(stamp).Append(',').Append(Quote(from)).Append(',').Append(Quote(to)).Append("\r\n");
        }

        try {
            File.AppendAllText(path, csv.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // The moves have happened either way; a missing record is not worth failing them over.
        }
    }

    private static string Quote(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : $"\"{value.Replace("\"", "\"\"")}\"";
}
