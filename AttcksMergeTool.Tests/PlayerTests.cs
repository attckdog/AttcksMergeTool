using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class TCodeTests
{
    private static List<ActionPoint> Points(params (int At, int Pos)[] points) =>
        [.. points.Select(point => new ActionPoint { At = point.At, Pos = point.Pos })];

    private static ScriptOverview Overview(params (string Axis, List<ActionPoint> Actions)[] tracks) =>
        new("Scene.funscript", [.. tracks.Select(track => new AxisTrack(track.Axis, "x", track.Actions))], 10_000);

    [Theory]
    [InlineData(0, "L00000I16")]
    [InlineData(50, "L05000I16")]
    [InlineData(100, "L09999I16")]
    [InlineData(150, "L09999I16")]
    public void Commands_carry_four_digits_and_an_interval(double position, string expected) =>
        Assert.Equal(expected, TCode.Command("L0", position, 16));

    [Fact]
    public void A_frame_interpolates_every_axis_onto_one_line() {
        ScriptOverview script = Overview(
            ("L0", Points((0, 0), (1000, 100))),
            ("R0", Points((0, 100), (1000, 0))));

        Assert.Equal("L02500I20 R07499I20", TCode.Frame(script, PlayerSettings.PlainAxes(), 250, 20));
    }

    [Fact]
    public void Ranges_limit_travel_and_disabled_or_custom_axes_are_not_sent() {
        ScriptOverview script = Overview(
            ("L0", Points((0, 100))),
            ("L1", Points((0, 100))),
            ("suck", Points((0, 100))));

        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[0].Min = 20;
        ranges[0].Max = 80;
        ranges[1].Enabled = false;

        Assert.Equal("L07999I10", TCode.Frame(script, ranges, 0, 10));
    }

    [Fact]
    public void Home_centres_each_enabled_axis_slowly() {
        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[5].Enabled = false;

        Assert.Equal("L05000I1000 L15000I1000 L25000I1000 R05000I1000 R15000I1000", TCode.Home(ranges));
    }

    [Fact]
    public void Home_goes_to_each_axis_rest_position_within_its_range() {
        List<AxisRange> ranges = [new AxisRange { Axis = "L0", Rest = 100, Min = 0, Max = 80 }, new AxisRange { Axis = "V0", Rest = AxisRange.DefaultRest("V0") }];

        Assert.Equal("L07999I1000 V00000I1000", TCode.Home(ranges));
    }

    /// <remarks>Turns at 1000 and 2000 are flat, so a quarter of the way in is a smoothstep's 84.375%, not a line's 75%.</remarks>
    [Fact]
    public void The_smooth_curve_eases_into_each_turn() {
        List<ActionPoint> actions = Points((0, 0), (1000, 100), (2000, 0), (3000, 100));

        Assert.Equal(75, TCode.PositionAt(actions, 1250, ScriptCurve.Linear), 6);
        Assert.Equal(84.375, TCode.PositionAt(actions, 1250, ScriptCurve.Smooth), 6);
    }

    [Fact]
    public void The_smooth_curve_never_overshoots_or_turns_back_between_keyframes() {
        List<ActionPoint> actions = Points((0, 0), (100, 90), (1000, 100), (1100, 10), (1150, 0));
        double previous = 0;

        for (int at = 0; at <= 1000; at += 5) {
            double position = TCode.PositionAt(actions, at, ScriptCurve.Smooth);
            Assert.InRange(position, previous - 1e-9, 100);
            previous = position;
        }

        for (int at = 1000; at <= 1150; at++) Assert.InRange(TCode.PositionAt(actions, at, ScriptCurve.Smooth), 0, 100);
    }

    [Fact]
    public void Scale_works_about_the_rest_position_and_invert_flips() {
        ScriptOverview script = Overview(("L0", Points((0, 100))), ("R0", Points((0, 80))));
        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[0].Scale = 50;
        ranges[3].Invert = true;

        // L0: 50 + (100 - 50) * 0.5 = 75. R0: 100 - 80 = 20.
        Assert.Equal("L07499I10 R02000I10", TCode.Frame(script, ranges, 0, 10));
    }

    [Fact]
    public void Scaling_up_is_clipped_to_the_axis_travel() {
        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[0].Scale = 300;

        Assert.Equal(100, TCode.Shape(90, ranges[0]));
        Assert.Equal(0, TCode.Shape(10, ranges[0]));
    }
}

public class DeviceSyncTests
{
    private static DeviceSync Sync() => new() {
        Script = new ScriptOverview("s", [new AxisTrack("L0", "x", [new ActionPoint { At = 0, Pos = 0 }, new ActionPoint { At = 100_000, Pos = 100 }])], 100_000),
        UpdateRateHz = 50
    };

    private static int IntervalOf(string line) => int.Parse(line[(line.IndexOf('I') + 1)..]);

    [Fact]
    public void Nothing_is_sent_while_paused() =>
        Assert.Null(Sync().Step(1000, playing: false, 1, 0));

    [Fact]
    public void Starting_eases_in_then_steady_playback_uses_the_update_interval() {
        DeviceSync sync = Sync();

        Assert.Equal(DeviceSync.EaseMs, IntervalOf(sync.Step(1000, true, 1, 0)!));
        Assert.Equal(DeviceSync.EaseMs - 20, IntervalOf(sync.Step(1020, true, 1, 20)!));
        Assert.Equal(sync.PeriodMs, IntervalOf(sync.Step(1000 + 700, true, 1, 700)!));
    }

    [Fact]
    public void A_seek_eases_in_again() {
        DeviceSync sync = Sync();
        sync.Step(1000, true, 1, 0);
        sync.Step(1700, true, 1, 700);

        Assert.Equal(DeviceSync.EaseMs, IntervalOf(sync.Step(50_000, true, 1, 720)!));
    }

    /// <remarks>Each command aims where the script will be when the move completes.</remarks>
    [Fact]
    public void Commands_aim_one_interval_ahead_plus_the_offset() {
        DeviceSync sync = Sync();
        sync.OffsetMs = 1000;
        sync.Step(10_000, true, 1, 0);

        // Steady: at 20_000ms media, plus 1000 offset, plus one 20ms interval = 21_020ms = 21.02%.
        string line = sync.Step(20_000, true, 1, 10_000)!;
        Assert.Equal("L02102I20", line);
    }

    private static DeviceSync SyncOver(params (int At, int Pos)[] points) => new() {
        Script = new ScriptOverview("s", [new AxisTrack("L0", "x", [.. points.Select(point => new ActionPoint { At = point.At, Pos = point.Pos })])], 100_000),
        UpdateRateHz = 50,
        AutoHomeDelayMs = 5000,
        AutoHomeDurationMs = 3000
    };

    [Fact]
    public void The_speed_limit_caps_each_move_from_the_last_position_sent() {
        DeviceSync sync = SyncOver((0, 100), (100_000, 100));
        sync.Ranges = [new AxisRange { Axis = "L0", SpeedLimit = 50 }];
        sync.HomeLine();

        // From rest (50), a 600ms ease at 50%/s may go 30: to 80, not 100.
        Assert.Equal("L07999I600", sync.Step(1000, true, 1, 0));
    }

    [Fact]
    public void After_the_script_ends_the_axis_waits_then_eases_to_rest_and_stops_sending() {
        DeviceSync sync = SyncOver((0, 0), (1000, 100));

        Assert.NotNull(sync.Step(500, true, 1, 0));
        Assert.Null(sync.Step(2500, true, 1, 2000));
        Assert.Null(sync.Step(6900, true, 1, 6900));

        // Part way home: between the end of the script (100) and rest (50).
        string moving = sync.Step(8500, true, 1, 8500)!;
        Assert.InRange(int.Parse(moving[2..6]), 5001, 9998);

        Assert.Equal("L05000I20", sync.Step(10_100, true, 1, 10_100));
        Assert.Null(sync.Step(10_120, true, 1, 10_120));
    }

    [Fact]
    public void Pausing_homes_too_and_resuming_eases_back_in() {
        DeviceSync sync = SyncOver((0, 0), (100_000, 100));
        sync.Step(500, true, 1, 0);

        Assert.Null(sync.Step(500, false, 1, 100));
        Assert.Equal("L05000I20", sync.Step(500, false, 1, 9000));

        Assert.EndsWith("I" + DeviceSync.EaseMs, sync.Step(500, true, 1, 9100));
    }

    [Fact]
    public void Auto_home_off_leaves_the_device_alone() {
        DeviceSync sync = SyncOver((0, 0), (1000, 100));
        sync.AutoHome = false;
        sync.Step(500, true, 1, 0);

        Assert.Null(sync.Step(20_000, true, 1, 19_500));
    }

    [Fact]
    public void A_long_hold_homes_only_when_asked_and_the_script_eases_back_in_after() {
        (int, int)[] script = [(0, 0), (1000, 100), (20_000, 100), (21_000, 0)];

        DeviceSync holdsOff = SyncOver(script);
        foreach (int t in new[] { 0, 1000, 2000, 10_000 }) holdsOff.Step(t, true, 1, t);
        Assert.Equal("L09999I20", holdsOff.Step(11_000, true, 1, 11_000));

        DeviceSync holdsOn = SyncOver(script);
        holdsOn.AutoHomeDuringHolds = true;
        foreach (int t in new[] { 0, 1000, 2000, 6500 }) holdsOn.Step(t, true, 1, t);
        Assert.Equal("L05000I20", holdsOn.Step(10_000, true, 1, 10_000));
        Assert.Null(holdsOn.Step(19_000, true, 1, 19_000));

        Assert.EndsWith("I" + DeviceSync.EaseMs, holdsOn.Step(20_100, true, 1, 20_100));
    }
}

public class PlaybackClockTests
{
    [Fact]
    public void Time_runs_on_between_coarse_reports() {
        var clock = new PlaybackClock();
        clock.Now(1000, true, 1, 0);

        Assert.Equal(1100, clock.Now(1000, true, 1, 100), 3);
    }

    [Fact]
    public void A_report_far_from_the_estimate_is_taken_as_a_seek() {
        var clock = new PlaybackClock();
        clock.Now(1000, true, 1, 0);

        Assert.Equal(60_000, clock.Now(60_000, true, 1, 50), 3);
    }

    [Fact]
    public void Small_drift_is_pulled_in_gradually() {
        var clock = new PlaybackClock();
        clock.Now(1000, true, 1, 0);

        // Estimate 1250, report 1200: moves a tenth of the way.
        Assert.Equal(1245, clock.Now(1200, true, 1, 250), 3);
    }
}

public class PlayerLibraryTests
{
    [Fact]
    public void Videos_from_many_folders_pair_with_scripts_from_many_others() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("VideosA/One.mp4");
        workspace.WriteVideo("VideosB/Deep/Two.mkv");
        workspace.WriteVideo("VideosB/Three.mp4");
        workspace.WriteScript("ScriptsA/One.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("ScriptsB/Two.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("ScriptsB/Two.twist.funscript", ScriptBuilder.Basic((0, 0)));

        var settings = new PlayerSettings {
            VideoFolders = [workspace.Path("VideosA"), workspace.Path("VideosB"), workspace.Path("Gone")],
            ScriptFolders = [workspace.Path("ScriptsA"), workspace.Path("ScriptsB")]
        };

        PlayerLibraryScan scan = PlayerLibrary.Scan(settings);

        Assert.Equal(["One", "Three", "Two"], scan.Items.Select(item => item.Name));
        Assert.Equal(["Yes", "-", "Multi"], scan.Items.Select(item => item.ScriptLabel));
        Assert.Equal([workspace.Path("Gone")], scan.MissingFolders);
    }

    [Fact]
    public void A_script_beside_the_video_wins_over_a_copy_elsewhere() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/One.mp4");
        string beside = workspace.WriteScript("Videos/One.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("AAA/One.funscript", ScriptBuilder.Basic((0, 0)));

        PlayerLibraryScan scan = PlayerLibrary.Scan(new PlayerSettings {
            VideoFolders = [workspace.Path("Videos")],
            ScriptFolders = [workspace.Path("AAA")]
        });

        Assert.Equal(Path.GetFullPath(beside), Path.GetFullPath(scan.Items[0].Scene!.MainScriptPath!));
    }
}

public class DeviceSyncRunnerTests
{
    private sealed class RecordingLink : ITCodeLink
    {
        public List<string> Lines { get; } = [];

        public string Description => "test";

        public void Send(string line) {
            lock (Lines) Lines.Add(line);
        }

        public void Dispose() { }
    }

    /// <remarks>Runs the real thread for a moment against a fake device and a player stuck at 50%.</remarks>
    [Fact]
    public void The_runner_streams_frames_while_playing_and_stops_when_paused() {
        var link = new RecordingLink();
        var sync = new DeviceSync {
            Script = new ScriptOverview("s", [new AxisTrack("L0", "x", [new ActionPoint { At = 0, Pos = 0 }, new ActionPoint { At = 100_000, Pos = 100 }])], 100_000),
            UpdateRateHz = 50
        };

        bool playing = true;

        using (var runner = new DeviceSyncRunner(link, sync, () => (50_000, Volatile.Read(ref playing), 1.0))) {
            Thread.Sleep(400);
            Volatile.Write(ref playing, false);
            Thread.Sleep(100);
        }

        int sent;
        lock (link.Lines) sent = link.Lines.Count;

        // 50 a second for about 0.4s; generous bounds, since test machines stall.
        Assert.InRange(sent, 5, 30);
        Assert.All(link.Lines, line => Assert.Matches(@"^L0\d{4}I\d+$", line));
        Assert.StartsWith("L05", link.Lines[0]);
    }
}
