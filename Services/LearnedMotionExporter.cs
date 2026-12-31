using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>What exporting one scene did.</summary>
/// <param name="Written">The files made.</param>
/// <param name="Skipped">Why nothing was made, or null when something was.</param>
public sealed record LearnedExportResult(IReadOnlyList<string> Written, string? Skipped = null);

/// <summary>
/// Writes <see cref="LearnedMotion"/> out as per-axis funscripts beside a scene's main script, so
/// that it can be merged, viewed, edited and played anywhere.
/// </summary>
/// <remarks>
/// Only axes the scene has no script for are written, and a file already there is never replaced.
/// The device's own shaping - range, scale, invert, speed limit - is left out: it is applied when
/// the exported script is played, as to any other.
/// </remarks>
public static class LearnedMotionExporter
{
    /// <summary>Marks a script as made up, so that learning does not learn from its own output.</summary>
    public const string GeneratedTag = "generated-motion";

    private const int SampleMs = 20;

    /// <summary>How far a straight line between keyframes may stray from the motion, in positions.</summary>
    private const double Tolerance = 1.5;

    private static readonly JsonSerializerOptions WriteOptions = new() {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static bool IsGenerated(Funscript script) =>
        script.Metadata?.Tags?.Contains(GeneratedTag, StringComparer.OrdinalIgnoreCase) == true;

    /// <summary>
    /// The axes to export and how each moves: those the player has set to learned motion, or,
    /// when none is, every axis something was learned for.
    /// </summary>
    public static IReadOnlyList<(string Axis, MotionSettings Motion)> AxesFor(IEnumerable<AxisRange> ranges, MotionPatternLibrary patterns) {
        List<(string Axis, MotionSettings Motion)> chosen = [.. ranges
            .Where(range => range.Enabled && range.Motion.Kind == MotionKind.Learned)
            .Select(range => (range.Axis.ToUpperInvariant(), range.Motion))];

        if (chosen.Count == 0) {
            chosen = [.. PlayerSettings.StandardAxes.Select(axis => (axis, new MotionSettings { Kind = MotionKind.Learned }))];
        }

        return [.. chosen.Where(entry => FunscriptAxisMap.IsExtraMotionAxis(entry.Axis) && patterns.CountFor(entry.Axis) > 0)];
    }

    public static async Task<LearnedExportResult> ExportAsync(
        SceneScripts? scene, MotionPatternLibrary patterns, IReadOnlyList<(string Axis, MotionSettings Motion)> axes, CancellationToken cancellationToken = default) {
        if (scene?.MainScriptPath is not { } main) return new LearnedExportResult([], "no stroke script");

        ScriptOverview overview = await ScriptAnalysis.LoadAsync(scene, cancellationToken);
        AxisTrack? stroke = overview.Tracks.FirstOrDefault(track => track.Axis.Equals(FunscriptAxisMap.RootAxisId, StringComparison.OrdinalIgnoreCase));
        if (stroke is null || StrokeClock.Lows(stroke.Actions).Count < 2) return new LearnedExportResult([], "no strokes to follow");

        string folder = Path.GetDirectoryName(main)!, name = Path.GetFileNameWithoutExtension(main);
        int seed = SeedOf(name);
        var written = new List<string>();

        foreach ((string axis, MotionSettings motion) in axes) {
            cancellationToken.ThrowIfCancellationRequested();

            if (overview.Tracks.Any(track => track.Axis.Equals(axis, StringComparison.OrdinalIgnoreCase))) continue;

            string path = Path.Combine(folder, $"{name}.{FunscriptAxisMap.AliasOf(axis)}{MediaFileScanner.FunscriptExtension}");
            if (File.Exists(path)) continue;

            // One seed for every axis, as in the player, so that they move together.
            if (MotionGenerator.CreateLearned(motion, seed, axis, patterns, stroke.Actions) is not { } generator) continue;

            List<ActionPoint> actions = Keyframes(generator.ValueAtScript, stroke.Actions[0].At, stroke.Actions[^1].At);
            await WriteNewAsync(path, actions, cancellationToken);
            written.Add(path);
        }

        return written.Count > 0 ? new LearnedExportResult(written) : new LearnedExportResult([], "already has those axes");
    }

    /// <summary>
    /// The fewest keyframes that keep straight lines between them close to <paramref name="valueAt"/>
    /// (Ramer-Douglas-Peucker, measured in position only).
    /// </summary>
    public static List<ActionPoint> Keyframes(Func<double, double> valueAt, int startMs, int endMs) {
        int count = ((endMs - startMs + SampleMs - 1) / SampleMs) + 1;
        var times = new int[count];
        var values = new double[count];

        for (int i = 0; i < count; i++) {
            times[i] = Math.Min(endMs, startMs + (i * SampleMs));
            values[i] = valueAt(times[i]);
        }

        var keep = new bool[count];
        keep[0] = keep[^1] = true;

        var spans = new Stack<(int From, int To)>();
        spans.Push((0, count - 1));

        while (spans.TryPop(out var span)) {
            (int from, int to) = span;
            double worst = Tolerance;
            int split = -1;

            for (int i = from + 1; i < to; i++) {
                double line = values[from] + ((values[to] - values[from]) * (times[i] - times[from]) / (times[to] - times[from]));
                double off = Math.Abs(values[i] - line);
                if (off <= worst) continue;

                worst = off;
                split = i;
            }

            if (split < 0) continue;

            keep[split] = true;
            spans.Push((from, split));
            spans.Push((split, to));
        }

        return [.. Enumerable.Range(0, count)
            .Where(i => keep[i])
            .Select(i => new ActionPoint { At = times[i], Pos = (int)Math.Round(values[i]) })];
    }

    /// <summary>Writes a new file, whole or not at all, and never over one that has appeared meanwhile.</summary>
    private static async Task WriteNewAsync(string path, List<ActionPoint> actions, CancellationToken cancellationToken) {
        var script = new Funscript {
            Actions = actions,
            Metadata = new FunscriptMetadata {
                Duration = actions[^1].At / 1000.0,
                Tags = [GeneratedTag]
            }
        };

        string temporary = path + ".tmp";

        try {
            // No BOM: some funscript players reject it.
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(script, WriteOptions), new UTF8Encoding(false), cancellationToken);
            File.Move(temporary, path, overwrite: false);
        } catch {
            File.Delete(temporary);
            throw;
        }
    }

    /// <summary>The same for a scene every time, so exporting again gives the same motion (FNV-1a).</summary>
    private static int SeedOf(string name) {
        uint hash = 2166136261;
        foreach (char c in name.ToUpperInvariant()) hash = unchecked((hash ^ c) * 16777619);
        return unchecked((int)hash);
    }
}
