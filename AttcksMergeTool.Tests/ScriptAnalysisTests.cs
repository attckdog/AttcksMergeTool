using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class ScriptAnalysisTests
{
    private static List<ActionPoint> Points(params (int At, int Pos)[] points) =>
        [.. points.Select(point => new ActionPoint { At = point.At, Pos = point.Pos })];

    [Fact]
    public void Speeds_leave_pauses_out_of_the_average() {
        // 100 units in 500ms (200/s), a one-second hold, then 50 units in 500ms (100/s).
        (double max, double average) = ScriptAnalysis.Speeds(Points((0, 0), (500, 100), (1500, 100), (2000, 50)));

        Assert.Equal(200, max, 3);
        Assert.Equal(150, average, 3);
    }

    [Fact]
    public void Buckets_average_the_moves_that_cross_them_and_are_empty_outside_the_script() {
        // Moves at 200/s for the first second, holds for the second; nothing after 2s.
        double[] buckets = ScriptAnalysis.SpeedBuckets(Points((0, 0), (500, 100), (1000, 0), (2000, 0)), 3000, 3);

        Assert.Equal(200, buckets[0], 3);
        Assert.Equal(0, buckets[1], 3);
        Assert.True(double.IsNaN(buckets[2]));
    }

    [Fact]
    public async Task Opening_any_file_of_a_scene_shows_every_axis_in_standard_order() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Scene.mp4");
        workspace.WriteScript("Scene.funscript", ScriptBuilder.Basic((0, 0), (1000, 100)).WithAxis("R1", (0, 50), (500, 60)));
        string twist = workspace.WriteScript("Scene.twist.funscript", ScriptBuilder.Basic((0, 10), (2000, 90)));
        workspace.WriteScript("Scene.surge.funscript", ScriptBuilder.Basic((0, 10), (100, 90)));

        ScriptOverview? overview = await ScriptAnalysis.LoadFileAsync(twist);

        Assert.NotNull(overview);
        Assert.Equal("Scene.funscript", overview.Title);
        Assert.Equal(["L0", "L1", "R0", "R1"], overview.Tracks.Select(track => track.Axis));
        Assert.Equal(2000, overview.DurationMs);
    }

    [Fact]
    public async Task A_video_with_no_scripts_has_nothing_to_show() {
        using var workspace = new TempWorkspace();
        string video = workspace.WriteVideo("Bare.mp4");

        Assert.Null(await ScriptAnalysis.LoadFileAsync(video));
    }

    [Fact]
    public async Task The_recorded_duration_sets_the_timeline_when_it_is_plausible() {
        using var workspace = new TempWorkspace();
        string path = workspace.WriteScript("Scene.funscript",
            ScriptBuilder.Basic((0, 0), (1000, 100)).WithMetadata(new FunscriptMetadata { Duration = 3.5 }));

        ScriptOverview? overview = await ScriptAnalysis.LoadFileAsync(path);

        Assert.Equal(3500, overview!.DurationMs);
    }
}
