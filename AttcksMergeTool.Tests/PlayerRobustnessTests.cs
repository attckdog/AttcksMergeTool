using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.UI;

namespace AttcksMergeTool.Tests;

public class PlayerRobustnessTests
{
    [Theory]
    [InlineData(0, 1, false, 2)]     // 1 is missing
    [InlineData(2, -1, false, 0)]
    [InlineData(-1, 1, false, 0)]
    [InlineData(2, 1, false, null)]  // 3 is missing, and the list ends
    [InlineData(2, 1, true, 0)]
    [InlineData(0, -1, true, null)]
    public void Next_passes_over_missing_videos(int current, int step, bool repeat, int? expected) =>
        Assert.Equal(expected, PlayOrder.Next(current, 4, step, repeat, i => i is 0 or 2));

    [Fact]
    public void Next_ends_when_nothing_can_be_played() =>
        Assert.Null(PlayOrder.Next(1, 3, 1, repeat: true, _ => false));

    private sealed class FailingLink(Exception failure) : ITCodeLink
    {
        public string Description => "failing";
        public void Send(string line) => throw failure;
        public void Dispose() { }
    }

    [Theory]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(ArgumentException))]
    public void Any_failure_on_the_sync_thread_is_reported_rather_than_ending_the_app(Type type) {
        var failure = (Exception)Activator.CreateInstance(type)!;
        var script = new ScriptOverview("t", [new AxisTrack("L0", "t", [new ActionPoint { At = 0 }, new ActionPoint { At = 60_000, Pos = 100 }])], 60_000);
        using var faulted = new ManualResetEventSlim();
        using var ready = new ManualResetEventSlim();
        Exception? reported = null;

        using var runner = new DeviceSyncRunner(new FailingLink(failure), new DeviceSync { Script = script }, () => {
            ready.Wait();
            return (1000, true, 1.0);
        });
        runner.Faulted += ex => {
            reported = ex;
            faulted.Set();
        };
        ready.Set();

        Assert.True(faulted.Wait(5000));
        Assert.Same(failure, reported);
    }

    [Theory]
    [InlineData(-500)]
    [InlineData(50)]
    [InlineData(5000)]
    public void The_waveform_paints_with_the_pointer_dragged_off_it(int y) {
        using var view = new ScriptWaveformView { Size = new Size(800, 200) };
        view.Overview = new ScriptOverview("t", [new AxisTrack("L0", "t", [new ActionPoint { At = 0 }, new ActionPoint { At = 1000, Pos = 100 }])], 1000);
        using var bitmap = new Bitmap(800, 200);
        using Graphics graphics = Graphics.FromImage(bitmap);

        Call(view, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, 400, y, 0));
        Call(view, "OnPaint", new PaintEventArgs(graphics, new Rectangle(0, 0, 800, 200)));
    }

    /// <summary>VLC hangs on a bare % in its marquee text.</summary>
    [Theory]
    [InlineData("Volume 75%", "Volume 75%%")]
    [InlineData("Muted", "Muted")]
    public void Percent_signs_are_escaped_for_the_picture(string text, string expected) =>
        Assert.Equal(expected, PlayerForm.MarqueeText(text));

    private static void Call(Control control, string method, object argument) =>
        control.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(control, [argument]);
}
