using System.Text.Json;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// Remembers each video's length and axis count between launches, so a library of hundreds
/// of videos is not probed again every time the player opens. An entry is only used while
/// the video and its scripts are unchanged on disk.
/// </summary>
public sealed class PlayerDetailsCache
{
    public const string DefaultFileName = "player-cache.json";

    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = false };

    private readonly Dictionary<string, Entry> _entries;
    private readonly object _lock = new();

    /// <summary>
    /// Bumped when what is measured changes, so older entries are measured again. 2: only
    /// movement axes are counted, so other versions of a script and vibration tracks are not.
    /// 3: the script's creator and the date added are read too.
    /// 4: scripts with decimal times can be read.
    /// </summary>
    private const int CurrentVersion = 4;

    /// <param name="Version">Which <see cref="CurrentVersion"/> measured it; 0 for entries from before versions.</param>
    public sealed record Entry(string Stamp, int? DurationMs, int AxisCount, DateTime Modified, int Version = 0, DateTime Added = default, string? Creator = null);

    private PlayerDetailsCache(Dictionary<string, Entry> entries, string? path) {
        _entries = entries;
        FilePath = path;
    }

    /// <summary>Where the cache is saved, or null for one kept only in memory.</summary>
    public string? FilePath { get; }

    public static PlayerDetailsCache InMemory() => new(new(StringComparer.OrdinalIgnoreCase), null);

    /// <summary>The cache at <paramref name="path"/>, or an empty one when it is missing or unreadable.</summary>
    public static PlayerDetailsCache Load(string path) {
        Dictionary<string, Entry>? entries = null;

        try {
            if (File.Exists(path)) entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path), SerializerOptions);
        } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            // A cache is only a shortcut; starting it again costs a rescan.
        }

        return new PlayerDetailsCache(new Dictionary<string, Entry>(entries ?? [], StringComparer.OrdinalIgnoreCase), path);
    }

    /// <summary>
    /// What changes when the video or any of its scripts does: their paths, sizes and write
    /// times. A different stamp means the cached details are stale.
    /// </summary>
    /// <param name="listed">
    /// The sizes and times a folder listing already gave, such as a <see cref="PlayerLibraryScan"/>'s.
    /// A file found there is not looked up on disk, which for a large library on a slow drive is
    /// the difference between an instant start and a long one.
    /// </param>
    public static string StampOf(PlayerItem item, IReadOnlyDictionary<string, FileStamp>? listed = null) {
        IEnumerable<string> files = [item.VideoPath, .. item.Scene is null ? [] : item.Scene.SiblingScriptPaths.Prepend(item.Scene.MainScriptPath).OfType<string>()];

        return string.Join('|', files.Select(file => {
            if (listed?.GetValueOrDefault(file) is { } stamp) return $"{file}:{stamp.Length}:{stamp.WriteTicks}";

            var info = new FileInfo(file);
            return info.Exists ? $"{file}:{info.Length}:{info.LastWriteTimeUtc.Ticks}" : file;
        }));
    }

    /// <param name="anyVersion">Also give what an earlier version measured, to show until it is measured again.</param>
    public VideoDetails? Get(PlayerItem item, string stamp, bool anyVersion = false) {
        lock (_lock) {
            return _entries.TryGetValue(item.VideoPath, out Entry? entry) && entry.Stamp == stamp && (anyVersion || entry.Version == CurrentVersion)
                ? new VideoDetails(entry.DurationMs, entry.AxisCount, entry.Modified, entry.Added, entry.Creator)
                : null;
        }
    }

    /// <summary>
    /// The length measured before, while the video itself is unchanged, even if its scripts
    /// or the way axes are counted have changed since: probing a large library again is slow.
    /// </summary>
    public int? KnownDuration(PlayerItem item, string stamp) {
        lock (_lock) {
            return _entries.TryGetValue(item.VideoPath, out Entry? entry) && VideoPart(entry.Stamp) == VideoPart(stamp) ? entry.DurationMs : null;
        }
    }

    /// <summary>The video's own part of a stamp, which comes first.</summary>
    private static string VideoPart(string stamp) => stamp.Split('|')[0];

    public void Set(PlayerItem item, string stamp, VideoDetails details) {
        lock (_lock) _entries[item.VideoPath] = new Entry(stamp, details.DurationMs, details.AxisCount, details.Modified, CurrentVersion, details.Added, details.Creator);
    }

    /// <summary>Writes the cache, dropping videos that are no longer in <paramref name="keep"/>.</summary>
    public void Save(IEnumerable<PlayerItem>? keep = null) {
        if (FilePath is null) return;

        string json;

        lock (_lock) {
            if (keep is not null) {
                var paths = new HashSet<string>(keep.Select(item => item.VideoPath), StringComparer.OrdinalIgnoreCase);
                foreach (string stale in _entries.Keys.Where(path => !paths.Contains(path)).ToList()) _entries.Remove(stale);
            }

            json = JsonSerializer.Serialize(_entries, SerializerOptions);
        }

        try {
            File.WriteAllText(FilePath, json);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Next launch reads the lengths again; nothing is lost but time.
        }
    }

    /// <summary>
    /// Measures <paramref name="item"/>: its length through <paramref name="probe"/>, and its
    /// axes by reading its scripts, embedded axes included.
    /// </summary>
    /// <param name="knownDurationMs">A length already measured, from <see cref="KnownDuration"/>, so the video is not probed again.</param>
    public static async Task<VideoDetails> ReadAsync(PlayerItem item, IMediaProbe probe, CancellationToken cancellationToken, int? knownDurationMs = null) {
        int? duration = knownDurationMs;

        try {
            duration ??= await probe.GetDurationMsAsync(item.VideoPath, cancellationToken);
        } catch (Exception ex) when (ex is ExternalToolException or IOException or System.ComponentModel.Win32Exception or InvalidOperationException) {
            duration = null;
        }

        int axes = 0;
        string? creator = null;

        if (item.Scene is { } scene) {
            ScriptOverview overview = await ScriptAnalysis.LoadAsync(scene, cancellationToken);
            creator = overview.Creator;
            // The stroke and every other movement axis; see FunscriptAxisMap.IsExtraMotionAxis.
            axes = overview.Tracks.Count(track => track.Axis == FunscriptAxisMap.RootAxisId || FunscriptAxisMap.IsExtraMotionAxis(track.Axis));
        }

        var file = new FileInfo(item.VideoPath);

        return file.Exists
            ? new VideoDetails(duration, axes, file.LastWriteTime, file.CreationTime, creator)
            : new VideoDetails(duration, axes, DateTime.MinValue, default, creator);
    }
}
