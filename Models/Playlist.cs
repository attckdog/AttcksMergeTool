using AttcksMergeTool.Services;

namespace AttcksMergeTool.Models;

/// <summary>
/// A named list of videos, by full path, played in the order it holds. A video is in it at most
/// once. Paths that are not in the library just now, such as on a drive that is unplugged, are
/// kept, so the playlist is whole again when the drive comes back.
/// </summary>
public sealed class Playlist
{
    public string Name { get; set; } = string.Empty;

    public List<string> Videos { get; set; } = [];

    public Playlist Clone() => new() { Name = Name, Videos = [.. Videos] };

    public bool Contains(string path) => Videos.Contains(path, StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds the paths not in the playlist already, at the end, in the order given. Returns how many were added.</summary>
    public int Add(IEnumerable<string> paths) {
        int added = 0;

        foreach (string path in paths) {
            if (Contains(path)) continue;

            Videos.Add(path);
            added++;
        }

        return added;
    }

    /// <summary>Takes the paths out. Returns how many were in it.</summary>
    public int Remove(IEnumerable<string> paths) {
        var gone = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        return Videos.RemoveAll(gone.Contains);
    }

    /// <summary>
    /// Swaps two videos' places. The player moves a video past the one beside it in the list
    /// as shown, which, with a filter on, need not be the one beside it here.
    /// </summary>
    public bool Swap(string a, string b) {
        int first = IndexOf(a);
        int second = IndexOf(b);

        if (first < 0 || second < 0 || first == second) return false;

        (Videos[first], Videos[second]) = (Videos[second], Videos[first]);
        return true;
    }

    public void Shuffle(Random random) {
        string[] videos = [.. Videos];
        random.Shuffle(videos);
        Videos = [.. videos];
    }

    /// <summary>The library's items for this playlist, in its order; videos the library does not have are left out.</summary>
    public List<PlayerItem> ItemsOf(IEnumerable<PlayerItem> library) {
        var byPath = new Dictionary<string, PlayerItem>(StringComparer.OrdinalIgnoreCase);
        foreach (PlayerItem item in library) byPath.TryAdd(item.VideoPath, item);

        return [.. Videos.Select(path => byPath.GetValueOrDefault(path)).OfType<PlayerItem>()];
    }

    private int IndexOf(string path) => Videos.FindIndex(video => string.Equals(video, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Drops blank and repeated paths, keeping the first of each, in place.</summary>
    public void Normalize() {
        Name = (Name ?? string.Empty).Trim();
        Videos = PlayerSettings.CleanFolders(Videos);
    }

    /// <summary>
    /// The playlists with blank names dropped and the later of two that share a name (case
    /// ignored) merged into the first, so a name always picks one playlist.
    /// </summary>
    public static List<Playlist> CleanAll(IEnumerable<Playlist?>? playlists) {
        var kept = new List<Playlist>();

        foreach (Playlist playlist in (playlists ?? []).OfType<Playlist>()) {
            playlist.Normalize();
            if (playlist.Name.Length == 0) continue;

            if (kept.FirstOrDefault(other => string.Equals(other.Name, playlist.Name, StringComparison.OrdinalIgnoreCase)) is { } same) {
                same.Add(playlist.Videos);
            } else {
                kept.Add(playlist);
            }
        }

        return kept;
    }
}
