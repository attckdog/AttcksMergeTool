using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// Counts a stroke script's strokes: a moment becomes how many strokes in it is, the fraction
/// being how far through that stroke. Each stroke runs from one low point to the next, so
/// motion laid out in strokes keeps time with the script however its tempo changes.
/// </summary>
/// <remarks>
/// Where the script has no strokes to follow - before the first, after the last, and in a pause -
/// the count carries on at the idle pace, so it never stops and never jumps.
/// </remarks>
public sealed class StrokeClock
{
    /// <summary>Quicker than this is a buzz, and is counted as part of a longer stroke.</summary>
    public const int MinStrokeMs = 250;

    /// <summary>Slower than this is a pause.</summary>
    public const int MaxStrokeMs = 3000;

    /// <summary>The script has to turn by this much for it to count as a stroke rather than a tremor.</summary>
    private const int MinTravel = 15;

    private readonly List<double> _starts = [];

    /// <summary>How far each stroke travels, or null for one made up to fill a pause.</summary>
    private readonly List<double?> _depths = [];

    private readonly double _idleMs;

    public StrokeClock(IReadOnlyList<ActionPoint> actions, double idleMs) {
        _idleMs = Math.Clamp(idleMs, MinStrokeMs, MaxStrokeMs);

        List<(int At, double Depth)> lows = Lows(actions);

        for (int i = 0; i + 1 < lows.Count; i++) {
            double start = lows[i].At, length = lows[i + 1].At - start;

            if (length <= MaxStrokeMs) {
                _starts.Add(start);
                _depths.Add(lows[i].Depth);
                continue;
            }

            int fill = Math.Max(1, (int)Math.Round(length / _idleMs));

            for (int k = 0; k < fill; k++) {
                _starts.Add(start + (length * k / fill));
                _depths.Add(null);
            }
        }

        if (lows.Count > 0) _starts.Add(lows[^1].At);
    }

    /// <summary>How many strokes in <paramref name="ms"/> is; negative before the first.</summary>
    public double PositionAt(double ms) {
        if (_starts.Count == 0) return ms / _idleMs;
        if (ms < _starts[0]) return (ms - _starts[0]) / _idleMs;
        if (ms >= _starts[^1]) return _starts.Count - 1 + ((ms - _starts[^1]) / _idleMs);

        int found = _starts.BinarySearch(ms);
        int i = found >= 0 ? found : ~found - 1;

        return i + ((ms - _starts[i]) / (_starts[i + 1] - _starts[i]));
    }

    /// <summary>
    /// The average length of <paramref name="count"/> strokes from <paramref name="first"/>, and
    /// how far they travel, or null when none of them is a real stroke.
    /// </summary>
    public (double PeriodMs, double? Depth) Describe(long first, int count) {
        double length = 0, depth = 0;
        int real = 0;

        for (long i = first; i < first + count; i++) {
            length += LengthOf(i);
            if (i < 0 || i >= _depths.Count || _depths[(int)i] is not { } travel) continue;

            depth += travel;
            real++;
        }

        return (length / count, real > 0 ? depth / real : null);
    }

    /// <summary>How long stroke number <paramref name="stroke"/> takes.</summary>
    public double LengthOf(long stroke) =>
        stroke < 0 || stroke >= _depths.Count ? _idleMs : _starts[(int)stroke + 1] - _starts[(int)stroke];

    /// <summary>The low point each stroke starts from, in order, with how far the script then rises.</summary>
    public static List<(int At, double Depth)> Lows(IReadOnlyList<ActionPoint> actions) {
        var lows = new List<(int At, double Depth)>();
        if (actions.Count == 0) return lows;

        bool rising = false;
        ActionPoint low = actions[0], high = actions[0];

        void Finish() {
            // The rise is known only once it is over.
            if (lows.Count > 0) lows[^1] = (lows[^1].At, Math.Max(lows[^1].Depth, high.Pos - low.Pos));
        }

        foreach (ActionPoint action in actions) {
            if (rising) {
                if (action.Pos > high.Pos) high = action;

                if (action.Pos <= high.Pos - MinTravel) {
                    Finish();
                    rising = false;
                    low = action;
                }
            } else {
                if (action.Pos < low.Pos) low = action;

                if (action.Pos >= low.Pos + MinTravel) {
                    if (lows.Count == 0 || low.At - lows[^1].At >= MinStrokeMs) lows.Add((low.At, 0));
                    rising = true;
                    high = action;
                }
            }
        }

        if (rising) Finish();

        return lows;
    }
}
