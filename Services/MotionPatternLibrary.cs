using System.Text.Json;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// A short passage from a real script: what each axis did over <see cref="Strokes"/> strokes,
/// sampled by how far through each stroke it was rather than by time.
/// </summary>
public sealed class MotionPhrase
{
    public const int Strokes = 8;
    public const int SamplesPerStroke = 12;
    public const int Length = Strokes * SamplesPerStroke;

    /// <summary>Samples are stored in half positions, so 0 to 100 fits a byte with a step to spare.</summary>
    private const double Unit = 2;

    /// <summary>The average length of its strokes.</summary>
    public int PeriodMs { get; set; }

    /// <summary>How far its strokes travel on average, 0 to 100.</summary>
    public int Depth { get; set; }

    /// <summary>Tells passages apart when one is drawn at random; the library numbers them.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public uint Id { get; set; }

    /// <summary>Each axis's samples, by axis code. The stroke itself, L0, is always there.</summary>
    public Dictionary<string, byte[]> Axes { get; set; } = [];

    public static byte Pack(double position) => (byte)Math.Round(Math.Clamp(position, 0, 100) * Unit);

    /// <summary>The position of <paramref name="axis"/> this many strokes in. The passage repeats from its end.</summary>
    public double ValueAt(string axis, double strokes) {
        byte[] samples = Axes[axis];
        double x = strokes * SamplesPerStroke;
        double floor = Math.Floor(x), t = x - floor;
        int i = (int)(((long)floor % Length + Length) % Length);

        double a = samples[(i + Length - 1) % Length], b = samples[i], c = samples[(i + 1) % Length], d = samples[(i + 2) % Length];
        double value = 0.5 * ((2 * b) + ((c - a) * t) + (((2 * a) - (5 * b) + (4 * c) - d) * t * t) + (((3 * b) - a - (3 * c) + d) * t * t * t));

        // Never past the samples either side, as the script curve never passes a keyframe.
        return Math.Clamp(value, Math.Min(b, c), Math.Max(b, c)) / Unit;
    }

    public double Mean(string axis) => Axes[axis].Average(sample => sample / Unit);

    internal bool IsUsable =>
        PeriodMs > 0 && Axes is { Count: > 0 } && Axes.Values.All(samples => samples is { Length: Length });
}

/// <summary>How far learning has got.</summary>
public sealed record PatternLearningProgress(int Done, int Total);

/// <summary>
/// Passages of motion taken from the user's own multi-axis scripts, for
/// <see cref="MotionKind.Learned"/> to play on axes that have no script.
/// </summary>
/// <remarks>
/// Only passages where an axis keeps time with the stroke are kept: those say how the axis
/// moves <em>with</em> a stroke, which carries over to another script. Movement that has nothing
/// to do with the stroke - random filler, or a camera pan - would be noise there.
/// </remarks>
public sealed class MotionPatternLibrary
{
    public const string DefaultFileName = "motion-patterns.json";

    private const int FormatVersion = 1;

    /// <summary>The most passages taken from one scene, so a long one does not crowd out the rest.</summary>
    private const int PhrasesPerScene = 4;

    /// <summary>How much of an axis's movement the stroke has to account for.</summary>
    private const double MinFit = 0.5;

    /// <summary>An axis spread less than this about its middle is as good as still.</summary>
    private const double MinSpread = 2;

    /// <summary>Faster than this between samples, in positions a second, is a glitch in the script.</summary>
    private const double MaxSpeed = 800;

    public int Version { get; set; }

    /// <summary>How many scenes the passages came from.</summary>
    public int Scenes { get; set; }

    public List<MotionPhrase> Phrases { get; set; } = [];

    public int CountFor(string axis) => Phrases.Count(phrase => phrase.Axes.ContainsKey(axis));

    /// <summary>The library saved at <paramref name="path"/>, or null when there is none or it cannot be used.</summary>
    public static MotionPatternLibrary? Load(string path) {
        try {
            if (!File.Exists(path)) return null;

            if (JsonSerializer.Deserialize<MotionPatternLibrary>(File.ReadAllText(path)) is not { Version: FormatVersion, Phrases: not null } library) return null;

            library.Phrases.RemoveAll(phrase => phrase is not { IsUsable: true });
            library.Number();
            return library.Phrases.Count > 0 ? library : null;
        } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) {
            return null;
        }
    }

    private void Number() {
        for (int i = 0; i < Phrases.Count; i++) Phrases[i].Id = (uint)i;
    }

    /// <summary>Writes the library, replacing the saved one only once the new one is complete.</summary>
    public void Save(string path) {
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>
    /// Learns from every scene among <paramref name="files"/>, which are funscripts and, so that
    /// scenes are told from axis files correctly, the videos beside them. Only reads.
    /// </summary>
    public static async Task<MotionPatternLibrary> LearnAsync(IEnumerable<string> files, IProgress<PatternLearningProgress>? progress = null, CancellationToken cancellationToken = default) {
        // Folder by folder: two scenes of the same name in different folders are different scenes.
        List<SceneScripts> scenes = [.. files
            .GroupBy(file => Path.GetDirectoryName(file) ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .OrderBy(folder => folder.Key, StringComparer.OrdinalIgnoreCase)
            .SelectMany(folder => {
                ILookup<bool, string> kinds = folder.ToLookup(file => Path.GetExtension(file).Equals(MediaFileScanner.FunscriptExtension, StringComparison.OrdinalIgnoreCase));
                return SceneScriptIndex.Build(kinds[true], kinds[false]);
            })
            .Where(scene => scene.MainScriptPath is not null)];

        var found = new (ulong Key, List<MotionPhrase> Phrases)[scenes.Count];
        int done = 0;

        // Reading is mostly parsing, so several at once, but leaving most of the PC free.
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6), CancellationToken = cancellationToken };

        await Parallel.ForEachAsync(Enumerable.Range(0, scenes.Count), options, async (i, token) => {
            ScriptOverview overview = await ScriptAnalysis.LoadAsync(scenes[i], token);
            
            // Motion made up from these patterns would only teach them back to themselves.
            List<AxisTrack> tracks = [.. overview.Tracks.Where(track => !track.Generated)];
            found[i] = (KeyOf(tracks), PhrasesOf(tracks));

            int now = Interlocked.Increment(ref done);
            if (now % 50 == 0 || now == scenes.Count) progress?.Report(new PatternLearningProgress(now, scenes.Count));
        });

        var library = new MotionPatternLibrary { Version = FormatVersion };
        var seen = new HashSet<ulong>();

        foreach ((ulong key, List<MotionPhrase> phrases) in found) {
            // The same scripts kept in two places count once.
            if (phrases.Count == 0 || !seen.Add(key)) continue;

            library.Scenes++;
            library.Phrases.AddRange(phrases);
        }

        library.Number();

        return library;
    }

    /// <summary>The best passages of one scene, spread over its length.</summary>
    public static List<MotionPhrase> PhrasesOf(IReadOnlyList<AxisTrack> tracks) {
        AxisTrack? stroke = tracks.FirstOrDefault(track => track.Axis.Equals(FunscriptAxisMap.RootAxisId, StringComparison.OrdinalIgnoreCase));
        List<AxisTrack> others = [.. tracks.Where(track => FunscriptAxisMap.IsExtraMotionAxis(track.Axis) && track.Actions.Count >= 2)];
        if (stroke is null || others.Count == 0) return [];

        List<(int At, double Depth)> lows = StrokeClock.Lows(stroke.Actions);
        int windows = (lows.Count - 1) / MotionPhrase.Strokes;
        var best = new (double Score, MotionPhrase Phrase)?[PhrasesPerScene];

        for (int w = 0; w < windows; w++) {
            int first = w * MotionPhrase.Strokes;
            if (PhraseAt(stroke, others, lows, first) is not { } candidate) continue;

            // The best of each quarter, so they are not all from one part of the scene.
            int part = w * PhrasesPerScene / windows;
            if (best[part] is not { } leader || candidate.Score > leader.Score) best[part] = candidate;
        }

        return [.. best.OfType<(double Score, MotionPhrase Phrase)>().Select(entry => entry.Phrase)];
    }

    private static (double Score, MotionPhrase Phrase)? PhraseAt(AxisTrack stroke, List<AxisTrack> others, List<(int At, double Depth)> lows, int first) {
        double depth = 0;

        for (int i = first; i < first + MotionPhrase.Strokes; i++) {
            if (lows[i + 1].At - lows[i].At > StrokeClock.MaxStrokeMs) return null;
            depth += lows[i].Depth;
        }

        double score = 0;
        var phrase = new MotionPhrase {
            PeriodMs = (lows[first + MotionPhrase.Strokes].At - lows[first].At) / MotionPhrase.Strokes,
            Depth = (int)Math.Round(depth / MotionPhrase.Strokes)
        };

        foreach (AxisTrack track in others) {
            // Past an axis's own keyframes it is only held still.
            if (track.Actions[0].At > lows[first].At || track.Actions[^1].At < lows[first + MotionPhrase.Strokes].At) continue;

            double[] samples = Sample(track.Actions, lows, first);
            double fit = Math.Max(Fit(samples, 1), Fit(samples, 2));
            if (fit < MinFit || Spread(samples) < MinSpread || TooFast(samples, lows, first)) continue;

            phrase.Axes[track.Axis.ToUpperInvariant()] = [.. samples.Select(MotionPhrase.Pack)];
            score += fit;
        }

        if (phrase.Axes.Count == 0) return null;

        phrase.Axes[FunscriptAxisMap.RootAxisId] = [.. Sample(stroke.Actions, lows, first).Select(MotionPhrase.Pack)];
        return (score, phrase);
    }

    private static double[] Sample(IReadOnlyList<ActionPoint> actions, List<(int At, double Depth)> lows, int first) {
        var samples = new double[MotionPhrase.Length];

        for (int i = 0; i < samples.Length; i++) {
            (int s, int k) = Math.DivRem(i, MotionPhrase.SamplesPerStroke);
            int start = lows[first + s].At, length = lows[first + s + 1].At - start;
            samples[i] = TCode.PositionAt(actions, start + (length * k / MotionPhrase.SamplesPerStroke), ScriptCurve.Linear);
        }

        return samples;
    }

    /// <summary>
    /// How much of the movement repeats every <paramref name="strokes"/> strokes: 1 when all of it
    /// does, about 0 for movement that ignores the stroke. (R-squared, adjusted for the points fitted.)
    /// </summary>
    private static double Fit(double[] samples, int strokes) {
        int cycle = strokes * MotionPhrase.SamplesPerStroke, repeats = samples.Length / cycle;
        double mean = samples.Average(), total = 0, left = 0;

        for (int k = 0; k < cycle; k++) {
            double average = 0;
            for (int r = 0; r < repeats; r++) average += samples[(r * cycle) + k] / repeats;

            for (int r = 0; r < repeats; r++) {
                double value = samples[(r * cycle) + k];
                left += (value - average) * (value - average);
                total += (value - mean) * (value - mean);
            }
        }

        return total <= 0 ? 0 : 1 - (left / (samples.Length - cycle) / (total / (samples.Length - 1)));
    }

    private static double Spread(double[] samples) {
        double mean = samples.Average();
        return Math.Sqrt(samples.Average(value => (value - mean) * (value - mean)));
    }

    private static bool TooFast(double[] samples, List<(int At, double Depth)> lows, int first) {
        // The last sample leads back to the first, since a passage runs on into its repeat.
        for (int i = 1; i <= samples.Length; i++) {
            int s = (i - 1) / MotionPhrase.SamplesPerStroke;
            double ms = (lows[first + s + 1].At - lows[first + s].At) / (double)MotionPhrase.SamplesPerStroke;
            if (Math.Abs(samples[i % samples.Length] - samples[i - 1]) * 1000 / ms > MaxSpeed) return true;
        }

        return false;
    }

    /// <summary>The same for two scenes with the same keyframes on the same axes (FNV-1a).</summary>
    private static ulong KeyOf(IReadOnlyList<AxisTrack> tracks) {
        ulong hash = 14695981039346656037;

        void Mix(int value) => hash = unchecked((hash ^ (uint)value) * 1099511628211);

        foreach (AxisTrack track in tracks) {
            foreach (char c in track.Axis) Mix(char.ToUpperInvariant(c));

            foreach (ActionPoint action in track.Actions) {
                Mix(action.At);
                Mix(action.Pos);
            }
        }

        return hash;
    }
}
