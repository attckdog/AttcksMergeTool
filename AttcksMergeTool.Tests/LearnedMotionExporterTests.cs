using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class LearnedMotionExporterTests
{
    private static readonly IReadOnlyList<(string, MotionSettings)> Pitch = [("R2", new MotionSettings { Kind = MotionKind.Learned })];

    private static MotionPatternLibrary Library() {
        (List<ActionPoint> stroke, List<ActionPoint> axis) = MotionPatternLibraryTests.Mirrored(40, 1000);
        var library = new MotionPatternLibrary { Version = 1 };
        library.Phrases.AddRange(MotionPatternLibrary.PhrasesOf([new AxisTrack("L0", "x", stroke), new AxisTrack("R1", "x", axis), new AxisTrack("R2", "x", axis)]));
        return library;
    }

    private static SceneScripts SceneIn(TempWorkspace workspace) => SceneScriptIndex.Build(workspace.Root).Single();

    [Fact]
    public async Task The_file_made_follows_the_motion_with_few_keyframes() {
        using var workspace = new TempWorkspace();
        (List<ActionPoint> stroke, _) = MotionPatternLibraryTests.Mirrored(60, 1400);
        workspace.WriteScript("Scene.funscript", new Funscript { Actions = stroke });

        LearnedExportResult result = await LearnedMotionExporter.ExportAsync(SceneIn(workspace), Library(), Pitch);
        Assert.Equal([workspace.Path("Scene.pitch.funscript")], result.Written);

        ScriptOverview overview = await ScriptAnalysis.LoadAsync(SceneIn(workspace));
        AxisTrack pitch = overview.Tracks.Single(track => track.Axis == "R2");

        Assert.True(pitch.Generated);
        Assert.Equal((stroke[0].At, stroke[^1].At), (pitch.Actions[0].At, pitch.Actions[^1].At));
        Assert.InRange(pitch.Actions.Count, 100, 900);

        for (int i = 1; i < 59; i++) {
            Assert.InRange(TCode.PositionAt(pitch.Actions, i * 1400), 67, 73);
            Assert.InRange(TCode.PositionAt(pitch.Actions, (i * 1400) + 700), 27, 33);
        }
    }

    [Fact]
    public async Task Axes_already_scripted_and_files_already_there_are_left_alone() {
        using var workspace = new TempWorkspace();
        (List<ActionPoint> stroke, List<ActionPoint> axis) = MotionPatternLibraryTests.Mirrored(40, 1000);
        workspace.WriteScript("Scene.funscript", new Funscript { Actions = stroke, Axes = [new FunscriptAxis { Id = "R1", Actions = axis }] });

        // Unreadable, so it gives the scene no axis, but it is still someone's file.
        File.WriteAllText(workspace.Path("Scene.pitch.funscript"), "broken");

        LearnedExportResult result = await LearnedMotionExporter.ExportAsync(
            SceneIn(workspace), Library(), [("R1", new MotionSettings()), .. Pitch]);

        Assert.Empty(result.Written);
        Assert.NotNull(result.Skipped);
        Assert.Equal("broken", workspace.ReadText("Scene.pitch.funscript"));
        Assert.Equal(2, Directory.GetFiles(workspace.Root).Length);
    }

    [Fact]
    public async Task A_scene_with_no_strokes_is_skipped() {
        using var workspace = new TempWorkspace();
        workspace.WriteScript("Flat.funscript", ScriptBuilder.Basic((0, 50), (9000, 50)));

        Assert.NotNull((await LearnedMotionExporter.ExportAsync(SceneIn(workspace), Library(), Pitch)).Skipped);
        Assert.NotNull((await LearnedMotionExporter.ExportAsync(null, Library(), Pitch)).Skipped);
    }

    [Fact]
    public async Task Exported_motion_is_not_learned_from() {
        using var workspace = new TempWorkspace();
        (List<ActionPoint> stroke, _) = MotionPatternLibraryTests.Mirrored(60, 1000);
        string main = workspace.WriteScript("Scene.funscript", new Funscript { Actions = stroke });
        LearnedExportResult result = await LearnedMotionExporter.ExportAsync(SceneIn(workspace), Library(), Pitch);

        Assert.Empty((await MotionPatternLibrary.LearnAsync([main, .. result.Written])).Phrases);
    }

    [Fact]
    public void The_axes_are_those_set_to_learned_or_else_all_that_were_learned() {
        MotionPatternLibrary library = Library();
        AxisRange roll = new() { Axis = "R1", Motion = new MotionSettings { Kind = MotionKind.Learned } };

        Assert.Equal(["R1"], LearnedMotionExporter.AxesFor([roll, new AxisRange { Axis = "R2" }], library).Select(entry => entry.Axis));
        Assert.Equal(["R1", "R2"], LearnedMotionExporter.AxesFor([new AxisRange { Axis = "R2" }], library).Select(entry => entry.Axis));
    }
}
