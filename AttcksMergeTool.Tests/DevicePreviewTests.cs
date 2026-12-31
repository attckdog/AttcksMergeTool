using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.Tests;

public class DevicePreviewTests
{
    private static DeviceSync Sync(int speedLimit = 0) {
        List<ActionPoint> stroke = [.. Enumerable.Range(0, 201).Select(i => new ActionPoint { At = i * 500, Pos = i % 2 * 100 })];
        List<AxisRange> ranges = PlayerSettings.PlainAxes();
        ranges[4].SpeedLimit = speedLimit;

        var sync = new DeviceSync { Script = new ScriptOverview("s", [new AxisTrack("L0", "x", stroke)], 100_000), Ranges = ranges, UpdateRateHz = 50, AutoHomeDelayMs = 1000 };
        sync.HomeLine();
        return sync;
    }

    private static double Value(string line) => int.Parse(line[2..6]) / 99.99;

    [Fact]
    public void It_moves_only_that_axis_gently_and_stops_on_the_mark() {
        DeviceSync sync = Sync();
        sync.Step(0, true, 1, 0);
        sync.Preview("R1", 80);

        double last = 50;
        for (int now = 20; now <= 300; now += 20) {
            string line = sync.Step(now, true, 1, now)!;
            Assert.Matches(@"^R1\d{4}I20$", line);
            Assert.InRange(Value(line) - last, 0, 2.02);
            last = Value(line);
        }

        Assert.Equal(80, last, 1);
        Assert.Equal(80, sync.PositionOf("R1")!.Value, 6);
        Assert.Null(sync.Step(320, true, 1, 320));
    }

    [Fact]
    public void It_keeps_to_a_slower_speed_limit() {
        DeviceSync sync = Sync(speedLimit: 25);
        sync.Preview("R1", 100);
        Assert.Equal(50.5, Value(sync.Step(0, false, 1, 0)!), 1);
    }

    [Fact]
    public void An_axis_never_moved_before_is_given_time_to_get_there() {
        DeviceSync sync = Sync();
        sync.Preview("R9", 20);

        Assert.Equal("R92000I1500", sync.Step(0, false, 1, 0));
        sync.Preview("R9", 30);
        Assert.Null(sync.Step(0, false, 1, 1000));
        Assert.EndsWith("I20", sync.Step(0, false, 1, 1500));
    }

    [Fact]
    public void Afterwards_the_script_eases_in_and_auto_home_waits_its_turn() {
        DeviceSync playing = Sync();
        playing.Step(0, true, 1, 0);
        playing.Preview("L0", 90);
        playing.Step(5000, true, 1, 5000);
        playing.StopPreview();
        Assert.EndsWith("I600", playing.Step(5020, true, 1, 5020));

        DeviceSync paused = Sync();
        paused.Step(0, true, 1, 0);
        paused.Step(0, false, 1, 20);
        paused.Preview("L0", 90);
        for (int now = 40; now < 9000; now += 20) paused.Step(0, false, 1, now);
        paused.StopPreview();

        Assert.Null(paused.Step(0, false, 1, 9000));
        Assert.Null(paused.Step(0, false, 1, 9900));
        Assert.InRange(Value(paused.Step(0, false, 1, 10_000)!), 89, 90.1);
    }
}
