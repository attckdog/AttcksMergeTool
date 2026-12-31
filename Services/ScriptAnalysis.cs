using System.Text.Json;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>One axis of a scene, ready to draw: its keyframes in time order and their speeds.</summary>
/// <param name="Axis">The canonical axis code, such as L0 or R1, or a custom axis name as given.</param>
/// <param name="SourcePath">The file the keyframes came from.</param>
/// <param name="Generated">Whether the file says it was made up by <see cref="LearnedMotionExporter"/>.</param>
public sealed record AxisTrack(string Axis, string SourcePath, IReadOnlyList<ActionPoint> Actions, bool Generated = false)
{
    public int ActionCount => Actions.Count;

    /// <summary>Fastest single move, in position units per second.</summary>
    public double MaxSpeed { get; } = ScriptAnalysis.Speeds(Actions).Max;

    /// <summary>Average speed while moving, in position units per second; pauses are left out.</summary>
    public double AverageSpeed { get; } = ScriptAnalysis.Speeds(Actions).Average;
}

/// <summary>Every axis of one scene, on a shared timeline.</summary>
/// <param name="Title">The main script's file name, or the scene name when there is none.</param>
/// <param name="DurationMs">The timeline's length: the video's, when the script records it, else the last keyframe.</param>
public sealed record ScriptOverview(string Title, IReadOnlyList<AxisTrack> Tracks, int DurationMs)
{
    /// <summary>Who the main script says made it, or null.</summary>
    public string? Creator { get; init; }

    /// <summary>The chapters and bookmarks to show, in time order.</summary>
    public IReadOnlyList<SceneMark> Marks { get; init; } = [];
}

/// <summary>Reads a scene's scripts and works out the numbers the script viewer draws.</summary>
public static class ScriptAnalysis
{
    /// <summary>The standard axes, in the order they are listed.</summary>
    private static readonly string[] AxisOrder = [FunscriptAxisMap.RootAxisId, "L1", "L2", "R0", "R1", "R2"];

    /// <summary>Speed of the move from <paramref name="from"/> to <paramref name="to"/>, in units per second.</summary>
    public static double SegmentSpeed(ActionPoint from, ActionPoint to) {
        int elapsed = to.At - from.At;
        return elapsed <= 0 ? 0 : Math.Abs(to.Pos - from.Pos) * 1000.0 / elapsed;
    }

    /// <summary>
    /// The fastest move, and the average speed over the time spent moving: total distance
    /// over total moving time, so a long hold does not drag the average down.
    /// </summary>
    public static (double Max, double Average) Speeds(IReadOnlyList<ActionPoint> actions) {
        double max = 0, distance = 0, movingMs = 0;

        for (int i = 1; i < actions.Count; i++) {
            int elapsed = actions[i].At - actions[i - 1].At;
            int travel = Math.Abs(actions[i].Pos - actions[i - 1].Pos);
            if (elapsed <= 0 || travel == 0) continue;

            max = Math.Max(max, travel * 1000.0 / elapsed);
            distance += travel;
            movingMs += elapsed;
        }

        return (max, movingMs > 0 ? distance * 1000.0 / movingMs : 0);
    }

    /// <summary>
    /// The timeline cut into <paramref name="count"/> equal slices, each holding the
    /// time-weighted average speed of the moves that cross it. A slice no move reaches -
    /// before the first keyframe or after the last - is <see cref="double.NaN"/>.
    /// </summary>
    public static double[] SpeedBuckets(IReadOnlyList<ActionPoint> actions, int durationMs, int count) {
        var sums = new double[count];
        var weights = new double[count];

        if (count <= 0 || durationMs <= 0) return sums;

        double slice = (double)durationMs / count;

        for (int i = 1; i < actions.Count; i++) {
            double start = actions[i - 1].At, end = actions[i].At;
            if (end <= start) continue;

            double speed = SegmentSpeed(actions[i - 1], actions[i]);
            int first = Math.Clamp((int)(start / slice), 0, count - 1);
            int last = Math.Clamp((int)(end / slice), 0, count - 1);

            for (int bucket = first; bucket <= last; bucket++) {
                double overlap = Math.Min(end, (bucket + 1) * slice) - Math.Max(start, bucket * slice);
                if (overlap <= 0) continue;

                sums[bucket] += speed * overlap;
                weights[bucket] += overlap;
            }
        }

        for (int bucket = 0; bucket < count; bucket++) {
            sums[bucket] = weights[bucket] > 0 ? sums[bucket] / weights[bucket] : double.NaN;
        }

        return sums;
    }

    /// <summary>
    /// The scene that <paramref name="path"/> belongs to - a video, its main script or one of
    /// its per-axis files - read from the folder it sits in. Null when it has no scripts.
    /// </summary>
    public static async Task<ScriptOverview?> LoadFileAsync(string path, CancellationToken cancellationToken = default) {
        string full = Path.GetFullPath(path);
        string folder = Path.GetDirectoryName(full)!;

        List<SceneScripts> scenes = SceneScriptIndex.Build(
            MediaFileScanner.FindFunscripts(folder),
            MediaFileScanner.FindVideos(folder));

        string name = Path.GetFileNameWithoutExtension(full);

        SceneScripts? scene =
            scenes.FirstOrDefault(scene => string.Equals(scene.MainScriptPath, full, StringComparison.OrdinalIgnoreCase)
                                           || scene.SiblingScriptPaths.Contains(full, StringComparer.OrdinalIgnoreCase))
            ?? scenes.FirstOrDefault(scene => string.Equals(scene.Name, name, StringComparison.OrdinalIgnoreCase));

        return scene is null ? null : await LoadAsync(scene, cancellationToken);
    }

    /// <summary>
    /// Every axis of <paramref name="scene"/>: the main script's stroke and embedded axes, and
    /// each per-axis file. Where two sources give the same axis, the first one read keeps it.
    /// An unreadable file is left out rather than failing the rest.
    /// </summary>
    public static async Task<ScriptOverview> LoadAsync(SceneScripts scene, CancellationToken cancellationToken = default) {
        var tracks = new List<AxisTrack>();
        int durationMs = 0;
        string? creator = null;
        IReadOnlyList<SceneMark> marks = [];

        void Add(string axis, string source, List<ActionPoint>? actions, bool generated) {
            if (actions is not { Count: > 0 }) return;
            if (tracks.Any(track => string.Equals(track.Axis, axis, StringComparison.OrdinalIgnoreCase))) return;

            tracks.Add(new AxisTrack(axis, source, [.. actions.OrderBy(action => action.At)], generated));
        }

        if (scene.MainScriptPath is { } main && await TryReadAsync(main, cancellationToken) is { } script) {
            // A merge carries its sources' tags over, so its axes may be made up in part.
            bool generated = LearnedMotionExporter.IsGenerated(script);
            Add(FunscriptAxisMap.RootAxisId, main, script.Actions, generated: false);

            foreach (FunscriptAxis axis in script.Axes ?? []) {
                Add(FunscriptAxisMap.Resolve(axis.Id, axis.Id), main, axis.Actions, generated);
            }

            marks = SceneMarks.Combine([], SceneMarks.Of(script));
            creator = script.Metadata?.Creator?.Trim() is { Length: > 0 } name ? name : null;
            if (script.Metadata is { Duration: > 0 } metadata) durationMs = ToMs(metadata.Duration);
        }

        foreach (string sibling in scene.SiblingScriptPaths) {
            if (await TryReadAsync(sibling, cancellationToken) is not { } axisScript) continue;

            string alias = SceneScriptIndex.AxisAliasOf(scene, sibling);
            Add(FunscriptAxisMap.Resolve(alias, alias), sibling, axisScript.Actions, LearnedMotionExporter.IsGenerated(axisScript));
        }

        int lastAction = tracks.Count == 0 ? 0 : tracks.Max(track => track.Actions[^1].At);

        // The recorded duration is trusted only when it is in the right ballpark: some tools
        // write seconds and some milliseconds, and a wrong guess would squash every axis.
        if (durationMs < lastAction || durationMs > lastAction * 4 + 60_000) durationMs = lastAction;

        string title = scene.MainScriptPath is { } path ? Path.GetFileName(path) : scene.Name;

        return new ScriptOverview(title, [.. tracks.OrderBy(track => OrderOf(track.Axis)).ThenBy(track => track.Axis, StringComparer.OrdinalIgnoreCase)], durationMs) { Creator = creator, Marks = marks };
    }


    /// <summary>The position at <paramref name="at"/>, interpolated between the keyframes either side.</summary>
    public static int? PositionAt(IReadOnlyList<ActionPoint> actions, int at) {
        if (actions.Count == 0) return null;
        if (at <= actions[0].At) return actions[0].Pos;
        if (at >= actions[^1].At) return actions[^1].Pos;

        int low = 0, high = actions.Count - 1;

        while (high - low > 1) {
            int middle = (low + high) / 2;
            if (actions[middle].At <= at) low = middle;
            else high = middle;
        }

        ActionPoint a = actions[low], b = actions[high];
        if (b.At == a.At) return b.Pos;

        return (int)Math.Round(a.Pos + ((b.Pos - a.Pos) * (double)(at - a.At) / (b.At - a.At)));
    }
    private static int OrderOf(string axis) {
        int index = Array.FindIndex(AxisOrder, known => string.Equals(known, axis, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? AxisOrder.Length : index;
    }

    /// <summary>Metadata durations are usually seconds, but some tools write milliseconds.</summary>
    private static int ToMs(double duration) =>
        (int)Math.Min(int.MaxValue, duration > 100_000 ? duration : duration * 1000);

    private static async Task<Funscript?> TryReadAsync(string path, CancellationToken cancellationToken) {
        try {
            return await ScriptReader.ReadAsync(path, cancellationToken);
        } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) {
            return null;
        }
    }
}
