using System.Text.Json;

namespace AttcksMergeTool.Services;

/// <summary>
/// Remembers the hash of each video that has been read to tell whether it is a copy of another, so
/// that it is read once. A hash is only used while the file's size and time are what they were.
/// </summary>
public sealed class VideoFingerprints
{
    public const string DefaultFileName = "player-hashes.json";

    private readonly Dictionary<string, Entry> _entries;
    private readonly object _lock = new();

    public sealed record Entry(FileStamp Stamp, string Hash);

    private VideoFingerprints(Dictionary<string, Entry> entries, string? path) {
        _entries = entries;
        FilePath = path;
    }

    /// <summary>Where they are saved, or null when they are kept only in memory.</summary>
    public string? FilePath { get; }

    public static VideoFingerprints InMemory() => new(new(StringComparer.OrdinalIgnoreCase), null);

    /// <summary>Those saved at <paramref name="path"/>, or none when it is missing or unreadable.</summary>
    public static VideoFingerprints Load(string path) {
        Dictionary<string, Entry>? entries = null;

        try {
            if (File.Exists(path)) entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path));
        } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            // Only a shortcut: the videos are read again.
        }

        return new VideoFingerprints(new Dictionary<string, Entry>(entries ?? [], StringComparer.OrdinalIgnoreCase), path);
    }

    public string? Get(string video, FileStamp stamp) {
        lock (_lock) return _entries.TryGetValue(video, out Entry? entry) && entry.Stamp == stamp ? entry.Hash : null;
    }

    public void Set(string video, FileStamp stamp, string hash) {
        lock (_lock) _entries[video] = new Entry(stamp, hash);
    }

    /// <summary>Writes them, dropping those of videos not in <paramref name="keep"/>.</summary>
    public void Save(IEnumerable<string> keep) {
        if (FilePath is null) return;

        string json;

        lock (_lock) {
            var paths = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
            foreach (string stale in _entries.Keys.Where(path => !paths.Contains(path)).ToList()) _entries.Remove(stale);
            json = JsonSerializer.Serialize(_entries);
        }

        try {
            File.WriteAllText(FilePath, json);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // The next launch reads the videos again.
        }
    }
}
