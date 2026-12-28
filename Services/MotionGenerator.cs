using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// Made-up motion for one axis: a position (0 to 100, before the axis's range and shaping)
/// for any moment of motion time. Pure: the same settings, seed and time give the same position.
/// </summary>
public abstract class MotionGenerator
{
    protected MotionGenerator(MotionSettings settings) {
        Min = settings.Min;
        Max = settings.Max;
    }

    protected double Min { get; }

    protected double Max { get; }

    /// <summary>The position after <paramref name="ms"/> milliseconds of motion.</summary>
    public double ValueAt(double ms) => Math.Clamp(Min + (Unit(Math.Max(0, ms)) * (Max - Min)), 0, 100);

    /// <summary>
    /// Whether the motion keeps time with the scene's stroke script, so that it is asked for by
    /// script time, with <see cref="ValueAtScript"/>, rather than by how long it has run.
    /// </summary>
    public virtual bool FollowsScript => false;

    /// <summary>The position at <paramref name="scriptMs"/> in the scene's script, for motion that follows it.</summary>
    public double ValueAtScript(double scriptMs) => Math.Clamp(Min + (ScriptUnit(scriptMs) * (Max - Min)), 0, 100);

    /// <summary>The motion as a fraction, 0 to 1.</summary>
    protected abstract double Unit(double ms);

    protected virtual double ScriptUnit(double scriptMs) => throw new NotSupportedException();

    /// <summary>
    /// Motion learned from scripts for <paramref name="axis"/>, or null when nothing was learned for
    /// it. It follows <paramref name="stroke"/>, the scene's stroke script, when there is one.
    /// </summary>
    public static MotionGenerator? CreateLearned(MotionSettings settings, int seed, string axis, MotionPatternLibrary? patterns, IReadOnlyList<ActionPoint>? stroke = null) {
        string code = axis.ToUpperInvariant();
        List<MotionPhrase> phrases = [.. (patterns?.Phrases ?? []).Where(phrase => phrase.Axes.ContainsKey(code))];
        if (phrases.Count == 0) return null;

        // The stroke cannot follow itself: where it needs motion, it has no strokes.
        bool follows = stroke is { Count: >= 2 } && code != FunscriptAxisMap.RootAxisId;
        return new LearnedMotion(settings, seed, code, phrases, follows ? new StrokeClock(stroke!, settings.PeriodMs) : null);
    }

    /// <summary>
    /// The generator <paramref name="settings"/> describe, or null when they describe none or one
    /// that cannot run - a looped script that was not found or has fewer than two keyframes.
    /// </summary>
    public static MotionGenerator? Create(MotionSettings settings, int seed, ScriptCurve curve, IReadOnlyList<ActionPoint>? loopScript = null) =>
        settings.Kind switch {
            MotionKind.Pattern => new PatternMotion(settings),
            MotionKind.Random => new RandomMotion(settings, seed),
            MotionKind.Curve when settings.Points.Count > 0 => new CurveMotion(settings, curve),
            MotionKind.Script when loopScript is { Count: >= 2 } => new LoopMotion(settings, loopScript, curve),
            _ => null
        };
}

/// <summary>A repeating wave. The shapes are MultiFunPlayer's (MIT License, Yoooi).</summary>
public sealed class PatternMotion(MotionSettings settings) : MotionGenerator(settings)
{
    private readonly double _period = settings.PeriodMs;
    private readonly PatternShape _shape = settings.Shape;

    protected override double Unit(double ms) {
        double t = ms % _period / _period;

        switch (_shape) {
            case PatternShape.Triangle:
                return Math.Abs(Math.Abs((t * 2) - 1.5) - 1);
            case PatternShape.Saw:
                return t;
            case PatternShape.Square:
                return t < 0.5 ? 1 : 0;
            case PatternShape.DoubleBounce: {
                double x = (t * Math.PI * 2) - (Math.PI / 4);
                return (-(Math.Pow(Math.Sin(x), 5) + Math.Pow(Math.Cos(x), 5)) / 2) + 0.5;
            }
            case PatternShape.SharpBounce: {
                double x = (t + 0.41957) * Math.PI / 2;
                double s = Math.Sin(x) * Math.Sin(x), c = Math.Cos(x) * Math.Cos(x);
                return Math.Sqrt(Math.Max(c - s, s - c));
            }
            default:
                return (-Math.Sin(t * Math.PI * 2) / 2) + 0.5;
        }
    }
}

/// <summary>
/// Smooth wandering: a random position about once a period, joined by a curve that keeps its
/// speed through each one, with a smaller, faster wobble on top.
/// </summary>
public sealed class RandomMotion(MotionSettings settings, int seed) : MotionGenerator(settings)
{
    private readonly double _period = settings.PeriodMs;

    protected override double Unit(double ms) {
        double x = ms / _period;
        return Math.Clamp((Noise(x, seed) + (0.25 * Noise((x * 2.3) + 17.1, seed ^ 0x5bd1e995))) / 1.25, 0, 1);
    }

    /// <summary>Catmull-Rom through a random value at every whole <paramref name="x"/>.</summary>
    private static double Noise(double x, int seed) {
        long i = (long)Math.Floor(x);
        double f = x - i;

        double p0 = Lattice(i - 1, seed), p1 = Lattice(i, seed), p2 = Lattice(i + 1, seed), p3 = Lattice(i + 2, seed);

        return 0.5 * ((2 * p1) + ((p2 - p0) * f) + (((2 * p0) - (5 * p1) + (4 * p2) - p3) * f * f) + (((3 * p1) - p0 - (3 * p2) + p3) * f * f * f));
    }

    /// <summary>A repeatable random value in [0, 1] for one lattice point (SplitMix64).</summary>
    private static double Lattice(long i, int seed) {
        ulong z = unchecked((ulong)i * 0x9E3779B97F4A7C15UL + (ulong)(uint)seed * 0xBF58476D1CE4E5B9UL + 0x632BE59BD9B4E019UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        z ^= z >> 31;

        return (z >> 11) * (1.0 / (1UL << 53));
    }
}

/// <summary>A hand-drawn curve, repeated every period, joined smoothly from its end back to its start.</summary>
public sealed class CurveMotion : MotionGenerator
{
    private readonly int _period;
    private readonly List<ActionPoint> _actions;
    private readonly ScriptCurve _curve;

    public CurveMotion(MotionSettings settings, ScriptCurve curve) : base(settings) {
        _period = settings.PeriodMs;
        _curve = curve;

        List<ActionPoint> cycle = [.. settings.Points.Select(point => new ActionPoint { At = (int)Math.Round(point.T * _period), Pos = point.Pos })];
        _actions = Wrapped(cycle, _period);
    }

    protected override double Unit(double ms) => TCode.PositionAt(_actions, (int)Math.Round(ms % _period), _curve) / 100.0;

    /// <summary>
    /// The cycle with its last two points copied before it and its first two after, so the curve
    /// across the seam is shaped as if the cycle ran on.
    /// </summary>
    internal static List<ActionPoint> Wrapped(List<ActionPoint> cycle, int length) {
        int k = Math.Min(2, cycle.Count);

        return [
            .. cycle.Skip(cycle.Count - k).Select(point => new ActionPoint { At = point.At - length, Pos = point.Pos }),
            .. cycle,
            .. cycle.Take(k).Select(point => new ActionPoint { At = point.At + length, Pos = point.Pos })
        ];
    }
}

/// <summary>A funscript of its own, played round and round at a chosen speed.</summary>
public sealed class LoopMotion : MotionGenerator
{
    private readonly int _start;
    private readonly int _length;
    private readonly double _speed;
    private readonly List<ActionPoint> _actions;
    private readonly ScriptCurve _curve;

    public LoopMotion(MotionSettings settings, IReadOnlyList<ActionPoint> script, ScriptCurve curve) : base(settings) {
        List<ActionPoint> cycle = [.. script.OrderBy(action => action.At)];

        _start = cycle[0].At;
        _speed = settings.SpeedPercent / 100.0;
        _curve = curve;

        // From the last keyframe back to the first takes as long as the script's first move.
        _length = Math.Max(1, cycle[^1].At - _start + Math.Max(50, cycle[1].At - cycle[0].At));
        _actions = CurveMotion.Wrapped(cycle, _length);
    }

    protected override double Unit(double ms) =>
        TCode.PositionAt(_actions, _start + (int)Math.Round(ms * _speed % _length), _curve) / 100.0;
}
