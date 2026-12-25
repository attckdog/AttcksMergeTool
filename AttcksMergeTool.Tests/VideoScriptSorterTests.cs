using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class VideoScriptSorterTests
{
    private static VideoSortSettings SettingsFor(TempWorkspace workspace, params string[] scriptFolders) => new() {
        VideoFolder = workspace.Path("Videos"),
        ScriptFolders = [.. scriptFolders.Select(workspace.Path)]
    };

    private static VideoSortEntry EntryFor(VideoSortPlan plan, string fileName) =>
        Assert.Single(plan.Entries, entry => Path.GetFileName(entry.VideoPath) == fileName);

    [Fact]
    public async Task Videos_are_classified_by_the_scripts_that_carry_their_name() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Sibling.mp4");
        workspace.WriteVideo("Videos/Embedded.mp4");
        workspace.WriteVideo("Videos/Plain.mp4");
        workspace.WriteVideo("Videos/Bare.mp4");

        workspace.WriteScript("Videos/Sibling.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("Videos/Sibling.twist.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("Videos/Embedded.funscript", ScriptBuilder.Basic((0, 0)).WithAxis("R1", (0, 50)));
        workspace.WriteScript("Videos/Plain.funscript", ScriptBuilder.Basic((0, 0)));

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(SettingsFor(workspace));

        Assert.Equal(ScriptAvailability.MultiAxis, EntryFor(plan, "Sibling.mp4").Availability);
        Assert.Equal(["twist"], EntryFor(plan, "Sibling.mp4").Axes);
        Assert.Equal(ScriptAvailability.MultiAxis, EntryFor(plan, "Embedded.mp4").Availability);
        Assert.Equal(["R1"], EntryFor(plan, "Embedded.mp4").Axes);
        Assert.Equal(ScriptAvailability.SingleAxis, EntryFor(plan, "Plain.mp4").Availability);
        Assert.Equal(ScriptAvailability.NoScript, EntryFor(plan, "Bare.mp4").Availability);
    }

    /// <remarks>An embedded axis with no keyframes scripts nothing, so it is not multi-axis.</remarks>
    [Fact]
    public async Task An_empty_embedded_axis_does_not_count() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene.mp4");
        workspace.WriteScript("Videos/Scene.funscript", ScriptBuilder.Basic((0, 0)).WithAxis("R0"));

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(SettingsFor(workspace));

        Assert.Equal(ScriptAvailability.SingleAxis, EntryFor(plan, "Scene.mp4").Availability);
    }

    [Fact]
    public async Task Scripts_are_found_in_every_script_folder_and_their_subfolders() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/One.mp4");
        workspace.WriteVideo("Videos/Two.mp4");
        workspace.WriteScript("LibraryA/One.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("LibraryB/Deep/Two.roll.funscript", ScriptBuilder.Basic((0, 0)));

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(SettingsFor(workspace, "LibraryA", "LibraryB"));

        Assert.Equal(ScriptAvailability.SingleAxis, EntryFor(plan, "One.mp4").Availability);
        Assert.Equal(ScriptAvailability.MultiAxis, EntryFor(plan, "Two.mp4").Availability);
    }

    [Fact]
    public async Task Script_subfolders_are_skipped_when_asked() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Two.mp4");
        workspace.WriteScript("Library/Deep/Two.roll.funscript", ScriptBuilder.Basic((0, 0)));

        VideoSortSettings settings = SettingsFor(workspace, "Library");
        settings.SearchScriptSubfolders = false;

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(settings);

        Assert.Equal(ScriptAvailability.NoScript, EntryFor(plan, "Two.mp4").Availability);
    }

    [Fact]
    public async Task A_missing_script_folder_is_reported_not_fatal() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/One.mp4");

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(SettingsFor(workspace, "Nowhere"));

        Assert.Equal([workspace.Path("Nowhere")], plan.MissingScriptFolders);
        Assert.Single(plan.Entries);
    }

    /// <remarks>
    /// With both "My" and "My.Video" present, "My.Video.funscript" is the second video's main
    /// script, not a "video" axis of the first.
    /// </remarks>
    [Fact]
    public async Task The_longest_video_name_owns_a_script() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/My.mp4");
        workspace.WriteVideo("Videos/My.Video.mp4");
        workspace.WriteScript("Videos/My.Video.funscript", ScriptBuilder.Basic((0, 0)));

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(SettingsFor(workspace));

        Assert.Equal(ScriptAvailability.NoScript, EntryFor(plan, "My.mp4").Availability);
        Assert.Equal(ScriptAvailability.SingleAxis, EntryFor(plan, "My.Video.mp4").Availability);
    }

    [Fact]
    public async Task Sorting_moves_videos_and_the_scripts_beside_them_but_not_library_scripts() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Multi.mp4");
        workspace.WriteVideo("Videos/None.mp4");
        workspace.WriteScript("Videos/Multi.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("Library/Multi.surge.funscript", ScriptBuilder.Basic((0, 0)));

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(SettingsFor(workspace, "Library"));
        VideoSortResult result = VideoScriptSorter.Apply(plan);

        Assert.Equal(2, result.VideosMoved);
        Assert.Equal(1, result.ScriptsMoved);
        Assert.Empty(result.Failures);

        Assert.True(workspace.Exists("Videos/Multi-Axis/Multi.mp4"));
        Assert.True(workspace.Exists("Videos/Multi-Axis/Multi.funscript"));
        Assert.True(workspace.Exists("Library/Multi.surge.funscript"));
        Assert.True(workspace.Exists("Videos/No Script/None.mp4"));
        Assert.False(workspace.Exists("Videos/Multi.mp4"));

        string manifest = workspace.ReadText("Videos/" + VideoScriptSorter.ManifestFileName);
        Assert.Contains("Multi-Axis", manifest);
    }

    [Fact]
    public async Task A_blank_folder_name_leaves_that_group_in_place() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Bare.mp4");

        VideoSortSettings settings = SettingsFor(workspace);
        settings.NoScriptFolder = "";

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(settings);

        Assert.Null(EntryFor(plan, "Bare.mp4").Target);
        Assert.Equal(VideoScriptSorter.NoFolderNote, EntryFor(plan, "Bare.mp4").Note);
    }

    /// <remarks>
    /// Sorting again with subfolders included re-checks the videos already sorted, so one
    /// whose multi-axis script has since turned up moves across.
    /// </remarks>
    [Fact]
    public async Task A_resort_leaves_sorted_videos_alone_and_moves_ones_whose_scripts_changed() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Multi-Axis/Done.mp4");
        workspace.WriteScript("Videos/Multi-Axis/Done.pitch.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteVideo("Videos/No Script/Upgraded.mp4");
        workspace.WriteScript("Library/Upgraded.sway.funscript", ScriptBuilder.Basic((0, 0)));

        VideoSortSettings settings = SettingsFor(workspace, "Library");
        settings.IncludeVideoSubfolders = true;

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(settings);

        Assert.Equal(VideoScriptSorter.AlreadySortedNote, EntryFor(plan, "Done.mp4").Note);
        Assert.Equal(Path.GetFullPath(workspace.Path(@"Videos\Multi-Axis\Upgraded.mp4")), EntryFor(plan, "Upgraded.mp4").Target);
    }

    [Fact]
    public async Task A_name_already_taken_in_the_target_is_not_overwritten() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Bare.mp4");
        workspace.WriteVideo("Videos/No Script/Bare.mp4");

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(SettingsFor(workspace));

        VideoSortEntry entry = EntryFor(plan, "Bare.mp4");
        Assert.Null(entry.Target);
        Assert.StartsWith(VideoScriptSorter.NameTakenNote, entry.Note);
    }

    [Fact]
    public async Task Scripts_stay_behind_when_asked() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Plain.mp4");
        workspace.WriteScript("Videos/Plain.funscript", ScriptBuilder.Basic((0, 0)));

        VideoSortSettings settings = SettingsFor(workspace);
        settings.MoveScriptsWithVideos = false;

        VideoScriptSorter.Apply(await VideoScriptSorter.PlanAsync(settings));

        Assert.True(workspace.Exists("Videos/Single-Axis/Plain.mp4"));
        Assert.True(workspace.Exists("Videos/Plain.funscript"));
    }
}
