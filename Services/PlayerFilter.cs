namespace AttcksMergeTool.Services;

/// <summary>What is known about a video beyond its name, once it has been read.</summary>
/// <param name="DurationMs">The video's length, or null when it could not be measured.</param>
/// <param name="AxisCount">Axes its scripts carry: 0 for none, 1 for stroke only, more for multi-axis.</param>
/// <param name="Modified">When the video file last changed.</param>
/// <param name="Added">When the video file was made in its folder, which is when it was copied or downloaded there.</param>
/// <param name="Creator">Who its main script says made it, or null.</param>
public sealed record VideoDetails(int? DurationMs, int AxisCount, DateTime Modified, DateTime Added = default, string? Creator = null);

public enum ScriptFilter
{
    All,
    AnyScript,
    MultiAxis,
    SingleAxis,
    NoScript,

    /// <summary>More than one script to pick from.</summary>
    SeveralScripts
}

public enum FlagFilter
{
    All,
    Favorites,
    FlaggedForDelete,
    NotFlaggedForDelete,
    Unflagged
}

public enum PlayerSort
{
    Name,
    Length,
    Axes,
    Modified,
    Added
}

/// <summary>Which videos the player lists, and in what order. Remembered between launches.</summary>
public sealed class PlayerFilter
{
    /// <summary>Words that must all appear in the name, in any order.</summary>
    public string Text { get; set; } = string.Empty;

    public ScriptFilter Script { get; set; } = ScriptFilter.All;

    public FlagFilter Flags { get; set; } = FlagFilter.All;

    /// <summary>Shortest length shown, in minutes; null for no limit.</summary>
    public double? MinMinutes { get; set; }

    /// <summary>Longest length shown, in minutes; null for no limit.</summary>
    public double? MaxMinutes { get; set; }

    /// <summary>Only videos added in the last so many days; 0 for today, since midnight; null for any time.</summary>
    public int? AddedWithinDays { get; set; }

    public PlayerSort Sort { get; set; } = PlayerSort.Name;

    public bool Descending { get; set; }

    public PlayerFilter Clone() => (PlayerFilter)MemberwiseClone();

    /// <summary>Whether any filter beyond the default is in effect.</summary>
    public bool IsActive =>
        Text.Trim().Length > 0 || Script != ScriptFilter.All || Flags != FlagFilter.All
        || MinMinutes is not null || MaxMinutes is not null || AddedWithinDays is not null;

    /// <summary>
    /// Whether <paramref name="item"/> is shown. Until its details are read, what the file
    /// names say stands in: a per-axis file is multi-axis, and a length limit hides it, since
    /// its length is not known to be inside the limit.
    /// </summary>
    /// <param name="searched">What the words are looked for in; the name when omitted.</param>
    public bool Matches(PlayerItem item, VideoDetails? details, bool favorite, bool flaggedForDelete, string? searched = null) {
        foreach (string word in Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            if (!(searched ?? item.Name).Contains(word, StringComparison.OrdinalIgnoreCase)) return false;
        }

        int axes = AxisCountOf(item, details);

        bool scriptOk = Script switch {
            ScriptFilter.AnyScript => axes > 0,
            ScriptFilter.MultiAxis => axes > 1,
            ScriptFilter.SingleAxis => axes == 1,
            ScriptFilter.NoScript => axes == 0,
            ScriptFilter.SeveralScripts => item.Versions.Count > 1,
            _ => true
        };

        if (!scriptOk) return false;

        bool flagsOk = Flags switch {
            FlagFilter.Favorites => favorite,
            FlagFilter.FlaggedForDelete => flaggedForDelete,
            FlagFilter.NotFlaggedForDelete => !flaggedForDelete,
            FlagFilter.Unflagged => !favorite && !flaggedForDelete,
            _ => true
        };

        if (!flagsOk) return false;

        if (AddedWithinDays is { } days && !(details?.Added >= (days == 0 ? DateTime.Today : DateTime.Now.AddDays(-days)))) return false;

        if (MinMinutes is null && MaxMinutes is null) return true;
        if (details?.DurationMs is not { } duration) return false;

        double minutes = duration / 60_000.0;
        return (MinMinutes is not { } min || minutes >= min) && (MaxMinutes is not { } max || minutes <= max);
    }

    /// <summary>The movement axes, the stroke included: read from the scripts, or guessed from the file names.</summary>
    public static int AxisCountOf(PlayerItem item, VideoDetails? details) =>
        details?.AxisCount ?? (item.Scene is null ? 0 : 1 + item.MotionAxisFiles);

    /// <summary>The items shown, in order. Name breaks ties, so the order is always the same.</summary>
    public List<PlayerItem> Apply(
        IEnumerable<PlayerItem> items,
        Func<PlayerItem, VideoDetails?> details,
        Func<PlayerItem, bool> favorite,
        Func<PlayerItem, bool> flaggedForDelete) {
        List<PlayerItem> shown = [.. items.Where(item => Matches(item, details(item), favorite(item), flaggedForDelete(item)))];
        SortItems(shown, details);

        return shown;
    }

    /// <summary>Puts <paramref name="shown"/> in the chosen order.</summary>
    public void SortItems(List<PlayerItem> shown, Func<PlayerItem, VideoDetails?> details) {
        // Unknown lengths and dates sort last whichever way round.
        Comparison<PlayerItem> byKey = Sort switch {
            PlayerSort.Length => (a, b) => CompareKnown(details(a)?.DurationMs, details(b)?.DurationMs),
            PlayerSort.Axes => (a, b) => (Descending ? -1 : 1) * AxisCountOf(a, details(a)).CompareTo(AxisCountOf(b, details(b))),
            PlayerSort.Added => (a, b) => CompareKnown(details(a)?.Added.Ticks, details(b)?.Added.Ticks),
            PlayerSort.Modified => (a, b) => CompareKnown(details(a)?.Modified.Ticks, details(b)?.Modified.Ticks),
            _ => (a, b) => (Descending ? -1 : 1) * StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name)
        };

        shown.Sort((a, b) => byKey(a, b) is var order && order != 0
            ? order
            : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name) is var name && name != 0
                ? name
                : StringComparer.OrdinalIgnoreCase.Compare(a.VideoPath, b.VideoPath));

        return;

        int CompareKnown(long? a, long? b) =>
            (a, b) switch {
                (null, null) => 0,
                (null, _) => 1,
                (_, null) => -1,
                _ => (Descending ? -1 : 1) * a.Value.CompareTo(b.Value)
            };
    }
}
