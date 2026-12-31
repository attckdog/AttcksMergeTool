namespace AttcksMergeTool.Services;

public enum DurationFit
{
    /// <summary>As long as each other, to within a couple of seconds.</summary>
    Same,

    /// <summary>The script stops a little before the video, as it does for an ending with no action.</summary>
    EndsEarly,

    /// <summary>The script stops well before the video, so it may be for a shorter cut.</summary>
    MuchShorter,

    /// <summary>The script runs past the end of the video, so it is for another video or a longer cut.</summary>
    Longer
}

/// <summary>How well a script's length fits a video's, as a hint to whether they belong together.</summary>
/// <param name="DifferenceMs">The script's length less the video's.</param>
public readonly record struct DurationMatch(DurationFit Fit, int DifferenceMs)
{
    /// <summary>Encodes of one video differ by a few frames, and recorded lengths are often whole seconds.</summary>
    public const int ToleranceMs = 2000;

    /// <summary>The share of the video a script may leave unscripted at the end before it stands out.</summary>
    private const double UsualTail = 0.1;

    public static DurationMatch Of(int videoMs, int scriptMs) {
        int difference = scriptMs - videoMs;

        DurationFit fit = Math.Abs((long)difference) <= ToleranceMs ? DurationFit.Same
            : difference > 0 ? DurationFit.Longer
            : -difference <= videoMs * UsualTail ? DurationFit.EndsEarly
            : DurationFit.MuchShorter;

        return new DurationMatch(fit, difference);
    }

    public string Description => Fit switch {
        DurationFit.Same => "The lengths match.",
        DurationFit.EndsEarly => $"The script ends {Format(-DifferenceMs)} before the video.",
        DurationFit.MuchShorter => $"The script ends {Format(-DifferenceMs)} before the video: it may be for a shorter cut.",
        _ => $"The script is {Format(DifferenceMs)} longer than the video: it may be for another video or cut."
    };

    /// <summary>A length as m:ss, or h:mm:ss from an hour up.</summary>
    public static string Format(long ms) {
        var span = TimeSpan.FromMilliseconds(ms);
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours}:{span:mm\\:ss}" : span.ToString(@"m\:ss");
    }
}
