using System.Text.Json;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class MergeProjectTests
{
    private static MergeProject ProjectOf(TempWorkspace workspace, params string[] videos) {
        string[] paths = [.. videos.Select(video => FullPath(workspace, video))];
        var settings = new PlayerSettings { VideoFolders = [workspace.Root] };

        return MergeProject.FromPlaylist(new Playlist { Name = "Mix", Videos = [.. paths] }, PlayerLibrary.Scan(settings).Items);
    }

    /// <summary>As the library lists it, with the separators Windows uses.</summary>
    private static string FullPath(TempWorkspace workspace, string name) => Path.GetFullPath(workspace.Path(name));

    private static Task<bool> Run(TempWorkspace workspace, MergeProject project, FakeJobLogger logger, IReadOnlyList<VideoSegmentSettings>? settings = null, string output = "Out") =>
        new MergeCoordinator(
            logger, workspace.Options(output, skipUnscriptedVideos: true),
            settings ?? [.. project.Scenes.Select(scene => new VideoSegmentSettings { FilePath = scene.VideoPath })],
            new FakeProcessRunner(), new FakeMediaProbe { DefaultDurationMs = 2000 }, project: project).RunAsync();

    private static Funscript Merged(TempWorkspace workspace) => JsonSerializer.Deserialize<Funscript>(workspace.ReadText("Out.funscript"))!;

    /// <summary>Two videos called Scene, in different folders, each with its own script.</summary>
    private static void WriteVariants(TempWorkspace workspace) {
        workspace.WriteVideo("a/Scene.mp4");
        workspace.WriteScript("a/Scene.funscript", ScriptBuilder.Basic((0, 10), (1000, 11)));
        workspace.WriteVideo("b/Scene.mp4");
        workspace.WriteScript("b/Scene.funscript", ScriptBuilder.Basic((0, 20), (1000, 21)));
    }

    [Fact]
    public async Task Videos_of_one_name_keep_their_own_scripts_in_playlist_order() {
        using var workspace = new TempWorkspace();
        WriteVariants(workspace);
        workspace.WriteVideo("c/Not in it.mp4");
        workspace.WriteScript("c/Not in it.funscript", ScriptBuilder.Basic((0, 99)));

        Assert.True(await Run(workspace, ProjectOf(workspace, "b/Scene.mp4", "a/Scene.mp4"), new FakeJobLogger()));
        Assert.Equal([20, 21, 10, 11], Merged(workspace).Actions!.Select(action => action.Pos));
    }

    [Fact]
    public async Task Videos_of_one_name_keep_their_own_trims() {
        using var workspace = new TempWorkspace();
        WriteVariants(workspace);
        MergeProject project = ProjectOf(workspace, "a/Scene.mp4", "b/Scene.mp4");

        Assert.True(await Run(workspace, project, new FakeJobLogger(), [
            new VideoSegmentSettings { FilePath = FullPath(workspace, "a/Scene.mp4") },
            new VideoSegmentSettings { FilePath = FullPath(workspace, "b/Scene.mp4"), UseTrim = true, StartTime = 0.5 }
        ]));

        Assert.Equal([10, 11, 21], Merged(workspace).Actions!.Select(action => action.Pos));
    }

    [Fact]
    public async Task Disabled_and_missing_videos_are_left_out_and_said_so() {
        using var workspace = new TempWorkspace();
        WriteVariants(workspace);
        workspace.WriteVideo("c/Gone.mp4");
        MergeProject project = ProjectOf(workspace, "c/Gone.mp4", "a/Scene.mp4", "b/Scene.mp4");
        File.Delete(workspace.Path("c/Gone.mp4"));

        var logger = new FakeJobLogger();
        Assert.True(await Run(workspace, project, logger, [new VideoSegmentSettings { FilePath = FullPath(workspace, "a/Scene.mp4"), Enabled = false }]));

        Assert.Equal([20, 21], Merged(workspace).Actions!.Select(action => action.Pos));
        Assert.True(logger.WarnedAbout("Gone.mp4"));
        Assert.True(logger.WarnedAbout("disabled"));
    }

    [Fact]
    public void An_axis_file_added_later_is_found_but_another_videos_script_is_not_taken_for_one() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("My.mp4");
        workspace.WriteVideo("My.Video.mp4");
        workspace.WriteScript("My.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("My.Video.funscript", ScriptBuilder.Basic((0, 0)));
        MergeProject project = ProjectOf(workspace, "My.mp4");

        string added = workspace.WriteScript("My.twist.funscript", ScriptBuilder.Basic((0, 0)));
        Assert.Equal([added], project.CurrentScenes().Single().Scripts!.SiblingScriptPaths);
    }

    [Fact]
    public async Task A_merge_that_would_overwrite_one_of_its_sources_is_refused() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Out.mp4");
        workspace.WriteScript("Out.funscript", ScriptBuilder.Basic((0, 0), (1000, 100)));
        string before = workspace.ReadText("Out.funscript");

        var logger = new FakeJobLogger();
        Assert.False(await Run(workspace, ProjectOf(workspace, "Out.mp4"), logger));

        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Equal(before, workspace.ReadText("Out.funscript"));
    }

    [Theory]
    [InlineData("Late: night?", "Late_ night_")]
    [InlineData("...", MergeOptions.DefaultOutputName)]
    public void The_output_is_named_after_the_playlist(string name, string expected) =>
        Assert.Equal(expected, new MergeProject(name, []).OutputName);
}
