using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// Builds TCode (v0.3) commands, the line protocol the SR6 and other OSR devices read:
/// an axis, its target as digits of a fraction, and how long to take getting there.
/// <c>L05000I16</c> moves the stroke axis to the middle over 16 milliseconds.
/// </summary>
public static partial class TCode
{
    [GeneratedRegex("^[LRVA][0-9]$", RegexOptions.IgnoreCase)]
    private static partial Regex AxisPattern();

    /// <summary>Whether <paramref name="axis"/> is a TCode channel, such as L0 or R2, rather than a custom name.</summary>
    public static bool IsDeviceAxis(string axis) => AxisPattern().IsMatch(axis);

    /// <summary>One axis command: <paramref name="position"/> (0 to 100) as four digits, reached over <paramref name="intervalMs"/>.</summary>
    public static string Command(string axis, double position, int intervalMs) {
        int value = (int)Math.Round(Math.Clamp(position, 0, 100) / 100.0 * 9999);
        string command = axis.ToUpperInvariant() + value.ToString("0000", CultureInfo.InvariantCulture);

        return intervalMs > 0 ? command + "I" + intervalMs.ToString(CultureInfo.InvariantCulture) : command;
    }

    /// <summary>
    /// Every enabled axis of <paramref name="script"/> at <paramref name="timeMs"/>, in one
    /// line, or null when no axis has anything to send.
    /// </summary>
    /// <remarks>
    /// A script position is shaped by the axis's scale and invert, then placed inside its
    /// range, so a range of 20 to 80 turns a full 0-100 stroke into the middle 60% of the
    /// device's travel. An axis the device cannot take - a custom name rather than a TCode
    /// channel - is skipped.
    /// </remarks>
    public static string? Frame(ScriptOverview script, IReadOnlyList<AxisRange> ranges, int timeMs, int intervalMs, ScriptCurve curve = ScriptCurve.Smooth) {
        var line = new StringBuilder();

        foreach (AxisTrack track in script.Tracks) {
            if (!IsDeviceAxis(track.Axis) || track.Actions.Count == 0) continue;
            if (RangeFor(ranges, track.Axis) is not { Enabled: true } range) continue;

            double position = PositionAt(track.Actions, timeMs, curve);
            if (line.Length > 0) line.Append(' ');
            line.Append(Command(track.Axis, ToDevice(position, range), intervalMs));
        }

        return line.Length == 0 ? null : line.ToString();
    }

    /// <summary>Every enabled standard axis to its rest position, slowly.</summary>
    public static string Home(IReadOnlyList<AxisRange> ranges, int intervalMs = 1000) =>
        string.Join(' ', ranges
            .Where(range => range.Enabled && IsDeviceAxis(range.Axis))
            .Select(range => Command(range.Axis, RestOf(range), intervalMs)));

    /// <summary>A script position (0 to 100) placed within the axis's range.</summary>
    public static double Scale(double position, AxisRange range) =>
        range.Min + (Math.Clamp(position, 0, 100) / 100.0 * (range.Max - range.Min));

    /// <summary>
    /// A script position after the axis's scale and invert, still 0 to 100: scale stretches
    /// or shrinks the stroke about the rest position, and invert flips it.
    /// </summary>
    public static double Shape(double position, AxisRange range) {
        double shaped = Math.Clamp(range.Rest + ((position - range.Rest) * range.Scale / 100.0), 0, 100);
        return range.Invert ? 100 - shaped : shaped;
    }

    /// <summary>Where on the device a script position ends up: shaped, then placed in the range.</summary>
    public static double ToDevice(double position, AxisRange range) => Scale(Shape(position, range), range);

    /// <summary>The axis's rest position, on the device.</summary>
    public static double RestOf(AxisRange range) => Scale(range.Rest, range);

    /// <summary>
    /// The position at <paramref name="timeMs"/>, between the keyframes either side and held
    /// at the first and last. Fractional, unlike the viewer's: the device moves in four-digit
    /// steps and rounding to whole positions would make slow moves stair-step.
    /// </summary>
    /// <remarks>
    /// <see cref="ScriptCurve.Smooth"/> is a monotone cubic (PCHIP): it slows into and out of
    /// each turn instead of reversing at full speed, and never overshoots a keyframe, so it
    /// cannot ask for travel past what the script wrote.
    /// </remarks>
    public static double PositionAt(IReadOnlyList<ActionPoint> actions, int timeMs, ScriptCurve curve = ScriptCurve.Smooth) {
        if (timeMs <= actions[0].At) return actions[0].Pos;
        if (timeMs >= actions[^1].At) return actions[^1].Pos;

        int low = 0, high = actions.Count - 1;

        while (high - low > 1) {
            int middle = (low + high) / 2;
            if (actions[middle].At <= timeMs) low = middle;
            else high = middle;
        }

        ActionPoint a = actions[low], b = actions[high];
        if (b.At == a.At) return b.Pos;

        double h = b.At - a.At;
        double t = (timeMs - a.At) / h;

        if (curve == ScriptCurve.Linear) return a.Pos + ((b.Pos - a.Pos) * t);

        double t2 = t * t, t3 = t2 * t;
        double value = (((2 * t3) - (3 * t2) + 1) * a.Pos)
            + ((t3 - (2 * t2) + t) * h * Slope(actions, low))
            + (((-2 * t3) + (3 * t2)) * b.Pos)
            + ((t3 - t2) * h * Slope(actions, high));

        return Math.Clamp(value, Math.Min(a.Pos, b.Pos), Math.Max(a.Pos, b.Pos));
    }

    /// <summary>The settings for <paramref name="axis"/>; a channel the settings do not list is sent at full range.</summary>
    public static AxisRange RangeFor(IReadOnlyList<AxisRange> ranges, string axis) {
        foreach (AxisRange range in ranges) {
            if (string.Equals(range.Axis, axis, StringComparison.OrdinalIgnoreCase)) return range;
        }

        // A channel the settings do not list, such as a vibration axis, is sent at full range.
        return new AxisRange { Axis = axis, Rest = AxisRange.DefaultRest(axis) };
    }

    /// <summary>Steepness of the segment from keyframe <paramref name="i"/> to the next, in position per millisecond.</summary>
    private static double Secant(IReadOnlyList<ActionPoint> actions, int i) {
        int elapsed = actions[i + 1].At - actions[i].At;
        return elapsed <= 0 ? 0 : (actions[i + 1].Pos - actions[i].Pos) / (double)elapsed;
    }

    private static double Gap(IReadOnlyList<ActionPoint> actions, int i) => actions[i + 1].At - actions[i].At;

    /// <summary>The PCHIP (Fritsch-Carlson) slope at keyframe <paramref name="i"/>: flat at every turn.</summary>
    private static double Slope(IReadOnlyList<ActionPoint> actions, int i) {
        int n = actions.Count;
        if (n == 2) return Secant(actions, 0);

        if (i == 0) return EndSlope(Gap(actions, 0), Gap(actions, 1), Secant(actions, 0), Secant(actions, 1));
        if (i == n - 1) return EndSlope(Gap(actions, n - 2), Gap(actions, n - 3), Secant(actions, n - 2), Secant(actions, n - 3));

        double before = Secant(actions, i - 1), after = Secant(actions, i);
        if (before * after <= 0) return 0;

        double hBefore = Gap(actions, i - 1), hAfter = Gap(actions, i);
        double w1 = (2 * hAfter) + hBefore, w2 = hAfter + (2 * hBefore);

        return (w1 + w2) / ((w1 / before) + (w2 / after));
    }

    /// <summary>The one-sided slope at the first or last keyframe, kept from overshooting.</summary>
    private static double EndSlope(double h0, double h1, double d0, double d1) {
        if (h0 + h1 <= 0) return 0;

        double slope = ((((2 * h0) + h1) * d0) - (h0 * d1)) / (h0 + h1);
        if (Math.Sign(slope) != Math.Sign(d0)) return 0;
        if (Math.Sign(d0) != Math.Sign(d1) && Math.Abs(slope) > Math.Abs(3 * d0)) return 3 * d0;

        return slope;
    }
}
