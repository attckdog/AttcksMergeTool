using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.Tests;

public class MotionGeneratorTests
{
    private static List<ActionPoint> Points(params (int At, int Pos)[] points) =>
        [.. points.Select(point => new ActionPoint { At = point.At, Pos = point.Pos })];

    private static MotionGenerator Make(MotionSettings settings, IReadOnlyList<ActionPoint>? loop = null, int seed = 1) =>
        MotionGenerator.Create(settings, seed, ScriptCurve.Smooth, loop)!;

    [Fact]
    public void A_sine_starts_in_the_middle_and_swings_between_min_and_max_each_period() {
        MotionGenerator sine = Make(new MotionSettings { Kind = MotionKind.Pattern, Shape = PatternShape.Sine, Min = 20, Max = 80, PeriodMs = 2000 });

        Assert.Equal(50, sine.ValueAt(0), 6);
        Assert.Equal(20, sine.ValueAt(500), 6);
        Assert.Equal(80, sine.ValueAt(1500), 6);
        Assert.Equal(sine.ValueAt(500), sine.ValueAt(2500), 6);
    }

    [Theory]
    [InlineData(PatternShape.Sine)]
    [InlineData(PatternShape.Triangle)]
    [InlineData(PatternShape.Saw)]
    [InlineData(PatternShape.Square)]
    [InlineData(PatternShape.DoubleBounce)]
    [InlineData(PatternShape.SharpBounce)]
    public void Every_pattern_stays_between_min_and_max_and_reaches_both(PatternShape shape) {
        MotionGenerator pattern = Make(new MotionSettings { Kind = MotionKind.Pattern, Shape = shape, Min = 10, Max = 90, PeriodMs = 1000 });
        double[] values = [.. Enumerable.Range(0, 1000).Select(ms => pattern.ValueAt(ms))];

        Assert.All(values, value => Assert.InRange(value, 10 - 1e-9, 90 + 1e-9));
        Assert.InRange(values.Min(), 10, 15);
        Assert.InRange(values.Max(), 85, 90);
    }

    [Fact]
    public void Random_motion_is_repeatable_for_a_seed_different_for_another_and_smooth() {
        var settings = new MotionSettings { Kind = MotionKind.Random, PeriodMs = 2000 };
        MotionGenerator first = Make(settings, seed: 7), again = Make(settings, seed: 7), other = Make(settings, seed: 8);

        double[] a = [.. Enumerable.Range(0, 400).Select(i => first.ValueAt(i * 50))];

        Assert.Equal(a, Enumerable.Range(0, 400).Select(i => again.ValueAt(i * 50)));
        Assert.NotEqual(a, Enumerable.Range(0, 400).Select(i => other.ValueAt(i * 50)));
        Assert.All(a, value => Assert.InRange(value, 0, 100));

        // It wanders over a good part of the travel, but never jumps.
        Assert.True(a.Max() - a.Min() > 40);
        for (int ms = 0; ms < 20_000; ms += 10) Assert.True(Math.Abs(first.ValueAt(ms + 10) - first.ValueAt(ms)) < 2);
    }

    [Fact]
    public void A_curve_repeats_and_runs_smoothly_across_the_seam() {
        MotionGenerator curve = Make(new MotionSettings {
            Kind = MotionKind.Curve,
            PeriodMs = 2000,
            Points = [new CurvePoint { T = 0, Pos = 0 }, new CurvePoint { T = 0.5, Pos = 100 }]
        });

        Assert.Equal(0, curve.ValueAt(0), 6);
        Assert.Equal(100, curve.ValueAt(1000), 6);
        Assert.Equal(0, curve.ValueAt(2000), 6);
        Assert.True(Math.Abs(curve.ValueAt(1990) - curve.ValueAt(2010)) < 1);
    }

    [Fact]
    public void A_looped_script_plays_round_at_its_speed() {
        List<ActionPoint> script = Points((1000, 0), (2000, 100), (3000, 0));

        // Its loop is the 2s of keyframes plus 1s, the length of its first move, back to the start.
        MotionGenerator loop = Make(new MotionSettings { Kind = MotionKind.Script }, script);
        Assert.Equal(0, loop.ValueAt(0), 6);
        Assert.Equal(100, loop.ValueAt(1000), 6);
        Assert.Equal(0, loop.ValueAt(3000), 6);
        Assert.Equal(100, loop.ValueAt(4000), 6);

        MotionGenerator doubled = Make(new MotionSettings { Kind = MotionKind.Script, SpeedPercent = 200 }, script);
        Assert.Equal(100, doubled.ValueAt(500), 6);
    }

    [Fact]
    public void Nothing_is_made_for_no_motion_or_a_script_that_is_not_there() {
        Assert.Null(MotionGenerator.Create(new MotionSettings(), 1, ScriptCurve.Smooth));
        Assert.Null(MotionGenerator.Create(new MotionSettings { Kind = MotionKind.Script }, 1, ScriptCurve.Smooth));
        Assert.Null(MotionGenerator.Create(new MotionSettings { Kind = MotionKind.Script }, 1, ScriptCurve.Smooth, Points((0, 0))));
    }

    [Fact]
    public void Normalizing_tidies_the_curve_and_cloning_copies_it() {
        var settings = new MotionSettings {
            Min = 90,
            Max = 10,
            Points = [new CurvePoint { T = 0.7, Pos = 150 }, new CurvePoint { T = -1, Pos = 20 }, new CurvePoint { T = 0.7, Pos = 5 }]
        };
        settings.Normalize();

        Assert.Equal((10, 90), (settings.Min, settings.Max));
        Assert.Equal([0, 0.7], settings.Points.Select(point => point.T));
        Assert.Equal([20, 100], settings.Points.Select(point => point.Pos));

        MotionSettings copy = settings.Clone();
        copy.Points[0].Pos = 77;
        Assert.Equal(20, settings.Points[0].Pos);
    }
}

public class MotionSyncTests
{
    private static List<ActionPoint> Points(params (int At, int Pos)[] points) =>
        [.. points.Select(point => new ActionPoint { At = point.At, Pos = point.Pos })];

    private static ScriptOverview Stroke(List<ActionPoint> actions) => new("s", [new AxisTrack("L0", "x", actions)], 100_000);

    private static string? Command(string? line, string axis) =>
        line?.Split(' ').FirstOrDefault(command => command.StartsWith(axis, StringComparison.Ordinal));

    [Fact]
    public void Gaps_are_the_lead_in_runs_of_holds_and_long_moves_and_the_end() {
        List<ActionPoint> actions = Points((6000, 0), (6500, 100), (7000, 100), (13_000, 100), (13_500, 0), (14_000, 100));

        Assert.Equal([(int.MinValue, 6000), (6500, 13_000), (14_000, int.MaxValue)], DeviceSync.Gaps(actions, 5000));
    }

    [Fact]
    public void Gaps_that_touch_merge_and_short_ones_do_not_count() {
        List<ActionPoint> actions = Points((1000, 0), (1500, 100), (3000, 100), (3500, 0), (4000, 0), (20_000, 0));

        // The lead-in is too short; 1500-3000 is a hold but under 5s; 3500 to the end is one long run.
        Assert.Equal([(3500, int.MaxValue)], DeviceSync.Gaps(actions, 5000));
    }

    [Fact]
    public void An_axis_with_no_script_is_driven_by_its_motion_while_playing() {
        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[3].Motion = new MotionSettings { Kind = MotionKind.Random, PeriodMs = 4000 };

        var sync = new DeviceSync { Script = Stroke(Points((0, 0), (100_000, 100))), Ranges = ranges, UpdateRateHz = 50 };

        string first = sync.Step(1000, true, 1, 0)!;
        Assert.Matches(@"^R0\d{4}I600$", Command(first, "R0"));
        Assert.Matches(@"^R0\d{4}I20$", Command(sync.Step(1700, true, 1, 700), "R0"));

        // Paused, it stops with the script.
        Assert.Null(sync.Step(1700, false, 1, 800));
    }

    [Fact]
    public void Motion_on_a_video_without_a_script_runs_only_when_allowed() {
        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[0].Motion = new MotionSettings { Kind = MotionKind.Pattern };

        var sync = new DeviceSync { Script = null, Ranges = ranges };
        Assert.Null(sync.Step(1000, true, 1, 0));

        sync.MotionWithoutScript = true;
        Assert.StartsWith("L0", sync.Step(1000, true, 1, 0));
    }

    [Fact]
    public void Filling_gaps_hands_the_axis_to_motion_and_back_in_time_for_the_script() {
        List<ActionPoint> actions = Points((0, 0), (500, 100), (1000, 0), (1500, 100), (12_000, 100), (12_500, 0), (13_000, 100));
        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[0].Motion = new MotionSettings { Kind = MotionKind.Pattern, Shape = PatternShape.Sine, Min = 40, Max = 60, FillGaps = true };

        var sync = new DeviceSync { Script = Stroke(actions), Ranges = ranges, UpdateRateHz = 50 };

        sync.Step(0, true, 1, 0);
        Assert.Equal("L00000I20", sync.Step(1000 - 20, true, 1, 980));

        // In the hold from 1.5s to 12s: the sine, eased in, kept between 40 and 60.
        string taken = sync.Step(3000, true, 1, 3000)!;
        Assert.EndsWith("I" + DeviceSync.EaseMs, taken);

        string swinging = sync.Step(5000, true, 1, 5000)!;
        Assert.EndsWith("I20", swinging);
        Assert.InRange(int.Parse(swinging[2..6]), 3999, 6000);

        // Given back once less than 600ms of the gap is left, aiming at where the script will be.
        Assert.Equal("L09999I600", sync.Step(11_401, true, 1, 11_401));
    }

    [Fact]
    public void Without_gap_filling_the_script_keeps_its_holds() {
        List<ActionPoint> actions = Points((0, 0), (1500, 100), (12_000, 100), (12_500, 0));
        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[0].Motion = new MotionSettings { Kind = MotionKind.Pattern };

        var sync = new DeviceSync { Script = Stroke(actions), Ranges = ranges, UpdateRateHz = 50 };
        sync.Step(2000, true, 1, 2000);

        Assert.Equal("L09999I20", sync.Step(5000, true, 1, 5000));
    }

    [Fact]
    public void Motion_goes_through_the_axis_range_and_shaping() {
        List<AxisRange> ranges = [new AxisRange { Axis = "R0", Min = 0, Max = 50, Invert = true, Motion = new MotionSettings { Kind = MotionKind.Curve, Points = [new CurvePoint { T = 0, Pos = 100 }] } }];

        var sync = new DeviceSync { Script = Stroke(Points((0, 0), (100_000, 0))), Ranges = ranges };

        // A curve held at 100, inverted to 0, placed in 0-50: the bottom of the range.
        Assert.Equal("R00000I600", Command(sync.Step(1000, true, 1, 0), "R0"));
    }
}

public class PlayerDefaultsTests
{
    [Fact]
    public void The_defaults_carry_the_tuned_SR6_setup() {
        var settings = new PlayerSettings();
        Dictionary<string, AxisRange> axes = settings.Axes.ToDictionary(axis => axis.Axis);

        Assert.Equal((29, 100, 200), (axes["L0"].Min, axes["L0"].Max, axes["L0"].OffsetMs));
        Assert.Equal((20, 81), (axes["R1"].Min, axes["R1"].Max));
        Assert.Equal((MotionKind.Pattern, PatternShape.Sine, 2857), (axes["L0"].Motion.Kind, axes["L0"].Motion.Shape, axes["L0"].Motion.PeriodMs));
        Assert.Equal((MotionKind.Pattern, PatternShape.Triangle), (axes["R0"].Motion.Kind, axes["R0"].Motion.Shape));
        Assert.All(new[] { "L1", "L2", "R1", "R2" }, axis => Assert.Equal(MotionKind.Random, axes[axis].Motion.Kind));
        Assert.All(settings.Axes, axis => Assert.True(axis.Motion.FillGaps));
        Assert.Equal((100, 100, 1000, true), (settings.OffsetMs, settings.UpdateRateHz, settings.AutoHomeDelayMs, settings.MotionWithoutScript));
    }

    [Fact]
    public void A_missing_standard_axis_comes_back_with_its_default_setup() {
        var settings = new PlayerSettings { Axes = [new AxisRange { Axis = "L0" }] };
        settings.Normalize();

        Assert.Equal((0, 100), (settings.Axes[0].Min, settings.Axes[0].Max));
        Assert.Equal((11, 87), (settings.Axes[2].Min, settings.Axes[2].Max));
    }

    [Fact]
    public void An_axis_offset_adds_to_the_player_offset() {
        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[0].OffsetMs = 1000;

        var sync = new DeviceSync {
            Script = new ScriptOverview("s", [new AxisTrack("L0", "x", [new ActionPoint { At = 0, Pos = 0 }, new ActionPoint { At = 100_000, Pos = 100 }])], 100_000),
            Ranges = ranges,
            UpdateRateHz = 50,
            OffsetMs = 1000
        };

        sync.Step(10_000, true, 1, 0);

        // 20_000ms media + 1000 + 1000 + one 20ms interval = 22_020ms = 22.02%.
        Assert.Equal("L02202I20", sync.Step(20_000, true, 1, 10_000));
    }
}
