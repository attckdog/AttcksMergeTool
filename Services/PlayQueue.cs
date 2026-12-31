using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// What the player goes through: the videos the library was showing when playing started, in that
/// order. Looking at something else in the library afterwards does not change what plays next.
/// </summary>
public sealed class PlayQueue(Random? random = null)
{
    private readonly ShuffleOrder _shuffle = new(random);

    /// <summary>Whether it holds a playlist as it is, and so should follow changes to it.</summary>
    private bool _wholePlaylist;

    /// <summary>What the videos were picked from, such as a playlist's or an author's name.</summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>The playlist they are from, or null.</summary>
    public string? PlaylistName { get; private set; }

    public IReadOnlyList<string> Videos { get; private set; } = [];

    /// <summary>The video last started.</summary>
    public string? Current { get; private set; }

    /// <summary>Replaces what is queued.</summary>
    /// <param name="playlist">The playlist the videos are from, all or some of them.</param>
    public void Fill(string title, IEnumerable<string> videos, Playlist? playlist = null) {
        Title = title;
        Videos = [.. videos];
        PlaylistName = playlist?.Name;
        _wholePlaylist = playlist is not null && playlist.Videos.All(new HashSet<string>(Videos, StringComparer.OrdinalIgnoreCase).Contains);
        _shuffle.Reset(null);
    }

    /// <summary>Takes up a playlist's new order and videos, when all of it was queued. Returns whether it changed.</summary>
    public bool Follow(PlayerSettings settings) {
        if (!_wholePlaylist || settings.FindPlaylist(PlaylistName) is not { } playlist) return false;
        if (playlist.Videos.SequenceEqual(Videos, StringComparer.OrdinalIgnoreCase)) return false;

        Videos = [.. playlist.Videos];
        return true;
    }

    /// <summary>Notes that a video started, picked here or by the user.</summary>
    public void Started(string path) {
        Current = path;
        _shuffle.Record(path);
    }

    /// <summary>Starts a fresh round of shuffling from the video playing.</summary>
    public void RestartShuffle() => _shuffle.Reset(Current);

    /// <summary>
    /// The video to play next, or before with a negative <paramref name="step"/>, or null at the
    /// end. Shuffled, anything but a playlist goes on without end.
    /// </summary>
    /// <param name="repeat">Whether a playlist starts again once it has played.</param>
    /// <param name="playable">Whether a video is still there; those that are not are passed over.</param>
    public string? Next(int step, bool shuffle, bool repeat, Func<string, bool> playable) {
        bool playlist = PlaylistName is not null;

        if (shuffle) {
            return step > 0
                ? _shuffle.Next(Videos, !playlist || repeat, playable)
                : _shuffle.Previous(Videos, playable);
        }

        int current = Videos.ToList().FindIndex(video => string.Equals(video, Current, StringComparison.OrdinalIgnoreCase));

        return PlayOrder.Next(current, Videos.Count, step, playlist && repeat, i => playable(Videos[i])) is { } next ? Videos[next] : null;
    }
}
