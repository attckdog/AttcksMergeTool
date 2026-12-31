using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class StrokeClockTests
{
    private static List<ActionPoint> Points(params (int At, int Pos)[] points) =>
        [.. points.Select(point => new ActionPoint { At = point.At, Pos = point.Pos })];

    [Fact]
    public void Strokes_are_counted_from_low_to_low_whatever_their_length() {
        var clock = new StrokeClock(Points((0, 0), (500, 100), (1000, 0), (2000, 80), (3000, 0), (3200, 50), (3400, 0), (3600, 100)), 1000);

        Assert.Equal(0, clock.PositionAt(0), 6);
        Assert.Equal(0.5, clock.PositionAt(500), 6);
        Assert.Equal(1.5, clock.PositionAt(2000), 6);
        Assert.Equal(2.5, clock.PositionAt(3200), 6);
        Assert.Equal((1500, 90), Rounded(clock.Describe(0, 2)));
    }

    [Fact]
    public void A_pause_and_both_ends_carry_on_at_the_idle_pace_without_a_jump() {
        var clock = new StrokeClock(Points((5000, 0), (5500, 100), (6000, 0), (16_000, 0), (16_500, 100), (17_000, 0), (17_500, 100)), 1000);

        Assert.Equal(-5, clock.PositionAt(0), 6);

        double last = clock.PositionAt(0);
        for (int ms = 10; ms < 30_000; ms += 10) {
            double now = clock.PositionAt(ms);
            Assert.InRange(now - last, 0.001, 0.03);
            last = now;
        }

        Assert.Null(clock.Describe(3, 4).Depth);
    }

    [Fact]
    public void Tremors_are_not_strokes_and_a_flat_script_has_none() {
        Assert.Empty(StrokeClock.Lows(Points((0, 50), (300, 55), (600, 50), (900, 56))));
        Assert.Equal(1.5, new StrokeClock(Points((0, 50), (5000, 50)), 1000).PositionAt(1500), 6);
    }

    private static (double, double?) Rounded((double PeriodMs, double? Depth) described) => (Math.Round(described.PeriodMs), described.Depth);
}

public class MotionPatternLibraryTests
{
    /// <summary>Strokes of <paramref name="periodMs"/>, with the axis low when the stroke is high.</summary>
    internal static (List<ActionPoint> Stroke, List<ActionPoint> Axis) Mirrored(int strokes, int periodMs, int low = 30, int high = 70) {
        List<ActionPoint> stroke = [], axis = [];

        for (int i = 0; i <= strokes * 2; i++) {
            stroke.Add(new ActionPoint { At = i * periodMs / 2, Pos = i % 2 == 0 ? 0 : 100 });
            axis.Add(new ActionPoint { At = i * periodMs / 2, Pos = i % 2 == 0 ? high : low });
        }

        return (stroke, axis);
    }

    private static List<AxisTrack> Tracks(List<ActionPoint> stroke, string axis, List<ActionPoint> actions) =>
        [new AxisTrack("L0", "x", stroke), new AxisTrack(axis, "x", actions)];

    [Fact]
    public void An_axis_that_moves_with_the_stroke_is_learned() {
        (List<ActionPoint> stroke, List<ActionPoint> pitch) = Mirrored(40, 1000);
        List<MotionPhrase> phrases = MotionPatternLibrary.PhrasesOf(Tracks(stroke, "R2", pitch));

        Assert.InRange(phrases.Count, 1, 4);
        Assert.All(phrases, phrase => {
            Assert.Equal((1000, 100), (phrase.PeriodMs, phrase.Depth));
            Assert.Equal(70, phrase.ValueAt("R2", 0), 1);
            Assert.Equal(30, phrase.ValueAt("R2", 0.5), 1);
            Assert.Equal(100, phrase.ValueAt("L0", 3.5), 1);
        });
    }

    [Fact]
    public void An_axis_that_is_still_or_ignores_the_stroke_is_not() {
        (List<ActionPoint> stroke, _) = Mirrored(40, 1000);
        List<ActionPoint> still = [.. Enumerable.Range(0, 41).Select(i => new ActionPoint { At = i * 1000, Pos = 50 })];
        List<ActionPoint> unrelated = [.. Enumerable.Range(0, 60).Select(i => new ActionPoint { At = i * 683, Pos = i * i * 37 % 101 })];

        Assert.Empty(MotionPatternLibrary.PhrasesOf(Tracks(stroke, "R2", still)));
        Assert.Empty(MotionPatternLibrary.PhrasesOf(Tracks(stroke, "R2", unrelated)));
        Assert.Empty(MotionPatternLibrary.PhrasesOf([new AxisTrack("L0", "x", stroke)]));
    }

    [Fact]
    public async Task Learning_reads_every_kind_of_scene_counts_copies_once_and_survives_saving() {
        using var workspace = new TempWorkspace();
        (List<ActionPoint> stroke, List<ActionPoint> axis) = Mirrored(40, 1000);
        (List<ActionPoint> slow, List<ActionPoint> slowAxis) = Mirrored(40, 1600);

        var embedded = new Funscript { Actions = stroke, Axes = [new FunscriptAxis { Id = "R1", Actions = axis }] };
        string[] files = [
            workspace.WriteScript("a/One.funscript", embedded),
            workspace.WriteScript("b/Copy.funscript", embedded),
            workspace.WriteScript("a/Two.funscript", new Funscript { Actions = slow }),
            workspace.WriteScript("a/Two.pitch.funscript", new Funscript { Actions = slowAxis }),
            workspace.WriteScript("a/Plain.funscript", new Funscript { Actions = stroke }),
            workspace.WriteVideo("a/One.mp4"),
            workspace.Path("a/Gone.funscript")
        ];

        MotionPatternLibrary learned = await MotionPatternLibrary.LearnAsync(files);
        Assert.Equal(2, learned.Scenes);
        Assert.True(learned.CountFor("R1") > 0 && learned.CountFor("R2") > 0);
        Assert.Equal(0, learned.CountFor("R0"));

        string path = workspace.Path("patterns.json");
        learned.Save(path);
        MotionPatternLibrary loaded = MotionPatternLibrary.Load(path)!;

        Assert.Equal(learned.Phrases.Select(phrase => (phrase.Id, phrase.PeriodMs)), loaded.Phrases.Select(phrase => (phrase.Id, phrase.PeriodMs)));
        Assert.Equal(learned.Phrases[0].Axes["L0"], loaded.Phrases[0].Axes["L0"]);
    }

    [Fact]
    public void A_missing_or_damaged_library_is_no_library() {
        using var workspace = new TempWorkspace();
        string path = workspace.Path("patterns.json");
        Assert.Null(MotionPatternLibrary.Load(path));

        foreach (string text in new[] { "{", "null", "{\"Version\":1,\"Phrases\":null}", "{\"Version\":1,\"Phrases\":[null,{\"PeriodMs\":500,\"Axes\":{\"R0\":\"AAAA\"}}]}" }) {
            File.WriteAllText(path, text);
            Assert.Null(MotionPatternLibrary.Load(path));
        }
    }
}

public class LearnedMotionTests
{
    private static MotionPatternLibrary Library(params (int PeriodMs, int Low, int High)[] scenes) {
        var library = new MotionPatternLibrary { Version = 1 };

        foreach ((int period, int low, int high) in scenes) {
            (List<ActionPoint> stroke, List<ActionPoint> axis) = MotionPatternLibraryTests.Mirrored(40, period, low, high);
            library.Phrases.AddRange(MotionPatternLibrary.PhrasesOf([new AxisTrack("L0", "x", stroke), new AxisTrack("R1", "x", axis), new AxisTrack("R2", "x", axis)]));
        }

        for (int i = 0; i < library.Phrases.Count; i++) library.Phrases[i].Id = (uint)i;
        return library;
    }

    private static readonly MotionSettings Settings = new() { Kind = MotionKind.Learned, PeriodMs = 1000 };

    [Fact]
    public void It_keeps_time_with_a_stroke_of_another_tempo() {
        (List<ActionPoint> stroke, _) = MotionPatternLibraryTests.Mirrored(60, 1400);
        MotionGenerator motion = MotionGenerator.CreateLearned(Settings, 1, "R2", Library((1000, 30, 70)), stroke)!;

        Assert.True(motion.FollowsScript);

        for (int i = 0; i < 50; i++) {
            Assert.Equal(70, motion.ValueAtScript(i * 1400), 0);
            Assert.Equal(30, motion.ValueAtScript((i * 1400) + 700), 0);
        }
    }

    [Fact]
    public void Played_faster_than_written_it_moves_less() {
        (List<ActionPoint> stroke, _) = MotionPatternLibraryTests.Mirrored(60, 500);
        MotionGenerator motion = MotionGenerator.CreateLearned(Settings, 1, "R2", Library((1000, 30, 70)), stroke)!;

        double[] values = [.. Enumerable.Range(100, 2000).Select(i => motion.ValueAtScript(i * 10))];
        Assert.InRange(values.Max() - values.Min(), 18, 22);
    }

    [Fact]
    public void One_quick_stroke_among_slow_ones_is_played_no_faster_than_written() {
        List<ActionPoint> stroke = [];
        int at = 0;

        for (int i = 0; i < 60; i++) {
            int period = i % 8 == 4 ? 300 : 1200;
            stroke.Add(new ActionPoint { At = at, Pos = 0 });
            stroke.Add(new ActionPoint { At = at + (period / 2), Pos = 100 });
            at += period;
        }

        MotionGenerator motion = MotionGenerator.CreateLearned(Settings, 1, "R2", Library((1000, 0, 100)), stroke)!;

        // Written as 100 in 500ms: 2 every 10ms, and a little over for the curve and the change of size.
        for (int ms = 0; ms < 50_000; ms += 10) {
            Assert.True(Math.Abs(motion.ValueAtScript(ms + 10) - motion.ValueAtScript(ms)) < 3, $"at {ms}");
        }
    }

    [Fact]
    public void Passages_join_smoothly_axes_agree_and_the_same_seed_repeats() {
        MotionPatternLibrary library = Library((1000, 0, 100), (1000, 30, 70), (1000, 45, 55), (1100, 10, 40), (900, 60, 90));
        MotionGenerator roll = MotionGenerator.CreateLearned(Settings, 5, "R1", library)!;
        MotionGenerator pitch = MotionGenerator.CreateLearned(Settings, 5, "R2", library)!;

        Assert.False(roll.FollowsScript);
        double last = roll.ValueAt(0);

        for (int ms = 0; ms < 100_000; ms += 10) {
            double now = roll.ValueAt(ms);
            Assert.True(Math.Abs(now - last) < 6, $"{last} to {now} at {ms}");
            Assert.Equal(now, pitch.ValueAt(ms), 6);
            last = now;
        }
    }

    [Fact]
    public void Nothing_learned_for_the_axis_means_no_motion() {
        Assert.Null(MotionGenerator.CreateLearned(Settings, 1, "R0", Library((1000, 30, 70))));
        Assert.Null(MotionGenerator.CreateLearned(Settings, 1, "R0", null));
    }

    [Fact]
    public void The_device_follows_the_stroke_on_an_axis_with_no_script_and_eases_after_a_seek() {
        (List<ActionPoint> stroke, _) = MotionPatternLibraryTests.Mirrored(100, 1000);
        List<AxisRange> ranges = [new AxisRange { Axis = "L0" }, new AxisRange { Axis = "R2", Motion = Settings }];

        var sync = new DeviceSync { Script = new ScriptOverview("s", [new AxisTrack("L0", "x", stroke)], 100_000), Ranges = ranges, UpdateRateHz = 50 };
        Assert.DoesNotContain("R2", sync.Step(980, true, 1, 0));

        // The patterns are read in the background, and are picked up once they are there.
        sync.Patterns = Library((1000, 30, 70));
        Assert.EndsWith("I600", sync.Step(1480, true, 1, 500));

        string high = sync.Step(5980, true, 1, 5000)!;
        Assert.InRange(int.Parse(high.Split("R2")[1][..4]), 6950, 7050);
        Assert.EndsWith("I20", high);

        Assert.EndsWith("I600", sync.Step(40_000, true, 1, 5020));
    }
}
