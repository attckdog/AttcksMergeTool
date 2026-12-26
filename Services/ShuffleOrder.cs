namespace AttcksMergeTool.Services;

/// <summary>
/// Picks videos at random, each one once before any comes round again, and remembers what
/// played so Previous can go back through it. Works in paths, so rebuilding, sorting or
/// filtering the list does not disturb it.
/// </summary>
public sealed class ShuffleOrder(Random? random = null)
{
    private readonly Random _random = random ?? Random.Shared;
    private readonly List<string> _history = [];
    private readonly HashSet<string> _played = new(StringComparer.OrdinalIgnoreCase);
    private int _position = -1;

    private string? Current => _position >= 0 ? _history[_position] : null;

    /// <summary>Forgets what has played, and starts from <paramref name="current"/>, if anything is playing.</summary>
    public void Reset(string? current) {
        _history.Clear();
        _played.Clear();
        _position = -1;

        if (current is not null) Record(current);
    }

    /// <summary>Notes that <paramref name="path"/> started, whether it was picked here or by the user.</summary>
    public void Record(string path) {
        _played.Add(path);
        if (Same(path, Current)) return;

        // One picked by hand after going back starts a new way forward.
        _history.RemoveRange(_position + 1, _history.Count - _position - 1);
        _history.Add(path);
        _position = _history.Count - 1;
    }

    /// <summary>
    /// The video to play next: the way forward again after going back, otherwise a random one of
    /// <paramref name="shown"/> not played yet. Null when there is none.
    /// </summary>
    /// <param name="repeat">
    /// Whether to start another round once everything has played. If not, this returns null that
    /// once, and the next call starts the new round.
    /// </param>
    public string? Next(IReadOnlyCollection<string> shown, bool repeat, Func<string, bool> playable) {
        if (Step(1, shown, playable) is { } again) return again;
        if (Pick(shown, playable) is { } path) return path;

        _played.Clear();
        if (Current is { } current) _played.Add(current);
        if (!repeat) return null;

        // With a single video, the only one to repeat is the one that just played.
        return Pick(shown, playable) ?? shown.FirstOrDefault(only => Same(only, Current) && playable(only));
    }

    /// <summary>The video that played before this one and is still in <paramref name="shown"/>, or null.</summary>
    public string? Previous(IReadOnlyCollection<string> shown, Func<string, bool> playable) => Step(-1, shown, playable);

    private string? Step(int step, IReadOnlyCollection<string> shown, Func<string, bool> playable) {
        var available = new HashSet<string>(shown, StringComparer.OrdinalIgnoreCase);

        for (int i = _position + step; i >= 0 && i < _history.Count; i += step) {
            if (!available.Contains(_history[i]) || !playable(_history[i])) continue;

            _position = i;
            return _history[i];
        }

        return null;
    }

    private string? Pick(IEnumerable<string> shown, Func<string, bool> playable) {
        List<string> left = [.. shown.Where(path => !_played.Contains(path))];

        while (left.Count > 0) {
            int index = _random.Next(left.Count);
            if (playable(left[index])) return left[index];

            left.RemoveAt(index);
        }

        return null;
    }

    private static bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
