namespace AttcksMergeTool.Models;

/// <summary>What makes up motion for an axis when its script does not drive it.</summary>
public enum MotionKind
{
    None,

    /// <summary>A repeating wave, such as a sine or a triangle.</summary>
    Pattern,

    /// <summary>Smooth wandering between random positions.</summary>
    Random,

    /// <summary>A repeating curve drawn by hand.</summary>
    Curve,

    /// <summary>A funscript of its own, played round and round.</summary>
    Script,

    /// <summary>Passages learned from the user's own multi-axis scripts, in time with the scene's strokes.</summary>
    Learned
}

/// <summary>The wave a <see cref="MotionKind.Pattern"/> repeats.</summary>
public enum PatternShape
{
    Sine,
    Triangle,
    Saw,
    Square,
    DoubleBounce,
    SharpBounce
}

/// <summary>One point of a hand-drawn curve: <see cref="T"/> is how far through the cycle (0 to 1), <see cref="Pos"/> the position there.</summary>
public sealed class CurvePoint
{
    public double T { get; set; }

    public int Pos { get; set; }

    public CurvePoint Clone() => (CurvePoint)MemberwiseClone();
}

/// <summary>
/// A motion generator for one axis. It drives an axis the scene has no script for, and, with
/// <see cref="FillGaps"/>, the long gaps in one it has.
/// </summary>
public sealed class MotionSettings
{
    public const int MinPeriodMs = 100;
    public const int MaxPeriodMs = 120_000;

    public MotionKind Kind { get; set; }

    /// <summary>The lowest position the motion reaches, 0 to 100, before the axis's own range and shaping.</summary>
    public int Min { get; set; }

    public int Max { get; set; } = 100;

    /// <summary>
    /// One cycle of a pattern or curve; for random motion, about the time between one random
    /// position and the next; for learned motion, one stroke where there is none to follow.
    /// </summary>
    public int PeriodMs { get; set; } = 2000;

    public PatternShape Shape { get; set; } = PatternShape.Sine;

    /// <summary>The hand-drawn curve, in cycle order.</summary>
    public List<CurvePoint> Points { get; set; } = DefaultPoints();

    /// <summary>The funscript a <see cref="MotionKind.Script"/> loops.</summary>
    public string ScriptPath { get; set; } = string.Empty;

    /// <summary>How fast the looped script plays, as a percentage.</summary>
    public int SpeedPercent { get; set; } = 100;

    /// <summary>Also take over in the script's long gaps, and before it starts and after it ends.</summary>
    public bool FillGaps { get; set; }

    /// <summary>How long a stretch of holding still, or a single keyframe-to-keyframe move, has to be to count as a gap.</summary>
    public int MinGapMs { get; set; } = 5000;

    public static List<CurvePoint> DefaultPoints() => [new CurvePoint { T = 0, Pos = 0 }, new CurvePoint { T = 0.5, Pos = 100 }];

    public MotionSettings Clone() {
        MotionSettings copy = (MotionSettings)MemberwiseClone();
        copy.Points = [.. Points.Select(point => point.Clone())];
        return copy;
    }

    /// <summary>Repairs what a hand-edit could leave behind, in place.</summary>
    public void Normalize() {
        if (!Enum.IsDefined(Kind)) Kind = MotionKind.None;
        if (!Enum.IsDefined(Shape)) Shape = PatternShape.Sine;

        Min = Math.Clamp(Min, 0, 100);
        Max = Math.Clamp(Max, 0, 100);
        if (Min > Max) (Min, Max) = (Max, Min);

        PeriodMs = Math.Clamp(PeriodMs, MinPeriodMs, MaxPeriodMs);
        SpeedPercent = Math.Clamp(SpeedPercent, 10, 400);
        MinGapMs = Math.Clamp(MinGapMs, 1000, 600_000);
        ScriptPath = (ScriptPath ?? string.Empty).Trim();

        // In order, inside the cycle, one point per moment.
        Points = [.. (Points ?? [])
            .Where(point => point is not null && double.IsFinite(point.T))
            .Select(point => new CurvePoint { T = Math.Clamp(point.T, 0, 0.999), Pos = Math.Clamp(point.Pos, 0, 100) })
            .GroupBy(point => Math.Round(point.T, 3))
            .Select(group => group.First())
            .OrderBy(point => point.T)];

        if (Points.Count == 0) Points = DefaultPoints();
    }
}
