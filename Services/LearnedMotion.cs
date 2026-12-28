using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// Plays passages learned from real scripts, one after another, in time with the scene's own
/// strokes. Each passage is picked at random from those closest in tempo and depth to the
/// strokes it will play over.
/// </summary>
/// <remarks>
/// Every axis is given the same seed and makes the same picks wherever it can, so the axes of
/// one passage mostly play together, as their script had them. With no strokes to follow it runs
/// at <see cref="MotionSettings.PeriodMs"/> a stroke.
/// </remarks>
public sealed class LearnedMotion : MotionGenerator
{
    /// <summary>How many of the closest passages one is picked from.</summary>
    private const int Choices = 60;

    /// <summary>How much of a passage's first stroke is spent fading over from the one before.</summary>
    private const double Fade = 0.5;

    private readonly string _axis;
    private readonly int _seed;
    private readonly double _idleMs;
    private readonly StrokeClock? _strokes;
    private readonly IReadOnlyList<MotionPhrase> _phrases;
    private readonly Dictionary<long, Pick> _picks = [];

    private sealed record Pick(MotionPhrase Phrase, double Mean);

    /// <param name="phrases">At least one, every one of which moves <paramref name="axis"/>.</param>
    public LearnedMotion(MotionSettings settings, int seed, string axis, IReadOnlyList<MotionPhrase> phrases, StrokeClock? strokes) : base(settings) {
        _axis = axis;
        _seed = seed;
        _phrases = phrases;
        _strokes = strokes;
        _idleMs = Math.Clamp(settings.PeriodMs, StrokeClock.MinStrokeMs, StrokeClock.MaxStrokeMs);
    }

    public override bool FollowsScript => _strokes is not null;

    protected override double Unit(double ms) => At(ms / _idleMs);

    protected override double ScriptUnit(double scriptMs) => At(_strokes!.PositionAt(scriptMs));

    private double At(double strokes) {
        long block = (long)Math.Floor(strokes / MotionPhrase.Strokes);
        double into = strokes - (block * MotionPhrase.Strokes);
        double value = Play(PickFor(block), into, strokes);

        if (into < Fade) {
            // The passage before runs on into its repeat while this one takes over.
            double t = into / Fade;
            double before = Play(PickFor(block - 1), into, strokes);
            value = before + ((value - before) * t * t * (3 - (2 * t)));
        }

        return Math.Clamp(value / 100, 0, 1);
    }

    /// <summary>The passage <paramref name="into"/> strokes in, <paramref name="strokes"/> into the scene.</summary>
    private double Play(Pick pick, double into, double strokes) =>
        pick.Mean + ((pick.Phrase.ValueAt(_axis, into) - pick.Mean) * GainAt(strokes, pick.Phrase.PeriodMs));

    /// <summary>
    /// Shrinks the movement over strokes quicker than it was written for, so that it is no faster
    /// on the device. It changes gradually, and through a quick stroke is never more than that
    /// stroke allows.
    /// </summary>
    private double GainAt(double strokes, double writtenMs) {
        long i = (long)Math.Floor(strokes);
        double before = Gain(i - 1), here = Gain(i), after = Gain(i + 1);
        double start = Math.Min(before, here), end = Math.Min(here, after);

        return start + ((end - start) * (strokes - i));

        double Gain(long stroke) => Math.Min(1, (_strokes?.LengthOf(stroke) ?? _idleMs) / writtenMs);
    }

    private Pick PickFor(long block) {
        if (_picks.TryGetValue(block, out Pick? known)) return known;
        if (_picks.Count > 64) _picks.Clear();

        (double period, double? depth) = _strokes?.Describe(block * MotionPhrase.Strokes, MotionPhrase.Strokes) ?? (_idleMs, null);

        // Twice the tempo counts for as much as 50 of depth.
        MotionPhrase phrase = _phrases
            .OrderBy(phrase => Math.Abs(Math.Log2(phrase.PeriodMs / period)) + (depth is { } wanted ? Math.Abs(phrase.Depth - wanted) / 50 : 0))
            .Take(Choices)
            .MinBy(phrase => Draw(phrase, block))!;

        return _picks[block] = new Pick(phrase, phrase.Mean(_axis));
    }

    /// <summary>
    /// A passage's lot in the draw for <paramref name="block"/>; the lowest wins. It depends on
    /// the passage and not the axis, which is what makes the axes agree, and passages that move
    /// more axes are favoured, so they agree more often.
    /// </summary>
    private double Draw(MotionPhrase phrase, long block) {
        ulong z = unchecked(((ulong)block * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)_seed << 32) ^ phrase.Id);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        z ^= z >> 31;

        double u = ((z >> 11) + 1) * (1.0 / ((1UL << 53) + 1));
        return -Math.Log(u) / (phrase.Axes.Count * phrase.Axes.Count);
    }
}
