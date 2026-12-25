using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

/// <summary>Layouts taken from a real library.</summary>
public class ScriptMatcherTests
{
    private static PlayerLibraryScan Scan(TempWorkspace workspace, params string[] scriptFolders) =>
        PlayerLibrary.Scan(new PlayerSettings {
            VideoFolders = [workspace.Path("Videos")],
            ScriptFolders = [.. scriptFolders.Select(workspace.Path)]
        });

    private static PlayerItem In(PlayerLibraryScan scan, string folder) =>
        scan.Items.Single(item => Path.GetFileName(Path.GetDirectoryName(item.VideoPath)) == folder);

    private static string? Folder(string? path) => path is null ? null : Path.GetFileName(Path.GetDirectoryName(path));

    /// <remarks>A pack with variants of one scene, one per folder, each scripted.</remarks>
    [Fact]
    public void Variants_of_one_name_in_sibling_folders_each_get_their_own_script() {
        using var workspace = new TempWorkspace();

        foreach (string variant in new[] { "hand", "kuchi" }) {
            workspace.WriteVideo($"Videos/Pack/{variant}/Scene.mp4");
            workspace.WriteScript($"Videos/Pack/{variant}/Scene.funscript", ScriptBuilder.Basic((0, 0)));
        }

        workspace.WriteScript("Videos/Pack/hand/Scene.roll.funscript", ScriptBuilder.Basic((0, 0)));

        PlayerLibraryScan scan = Scan(workspace);

        Assert.Equal("hand", Folder(In(scan, "hand").Scene!.MainScriptPath));
        Assert.Equal("kuchi", Folder(In(scan, "kuchi").Scene!.MainScriptPath));

        // Not even an axis the variant lacks is borrowed from another.
        Assert.Single(In(scan, "hand").Scene!.SiblingScriptPaths);
        Assert.Empty(In(scan, "kuchi").Scene!.SiblingScriptPaths);
    }

    [Fact]
    public void A_copy_with_no_script_of_its_own_uses_the_funscript_folder_first() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Main/Scene.mp4");
        workspace.WriteScript("Videos/Main/Scene.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteVideo("Videos/Favorites/Scene.mp4");
        workspace.WriteScript("Scripts/Scene.funscript", ScriptBuilder.Basic((0, 0)));

        PlayerLibraryScan scan = Scan(workspace, "Scripts");

        Assert.Equal("Main", Folder(In(scan, "Main").Scene!.MainScriptPath));
        Assert.Equal("Scripts", Folder(In(scan, "Favorites").Scene!.MainScriptPath));
    }

    [Fact]
    public void A_copy_falls_back_to_the_script_beside_the_original() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Main/Scene.mp4");
        workspace.WriteScript("Videos/Main/Scene.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteVideo("Videos/Favorites/Scene.mp4");

        Assert.Equal("Main", Folder(In(Scan(workspace), "Favorites").Scene!.MainScriptPath));
    }

    [Theory]
    [InlineData("easy", false)]
    [InlineData("REALISTIC", false)]
    [InlineData("handy", false)]
    [InlineData("vib", false)]
    [InlineData("valve", false)]
    [InlineData("suckManual", false)]
    [InlineData("roll", true)]
    [InlineData("R2", true)]
    [InlineData("L0", false)]
    public void Only_movement_axes_make_a_video_multi_axis(string suffix, bool multi) {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene.mp4");
        workspace.WriteScript("Videos/Scene.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript($"Videos/Scene.{suffix}.funscript", ScriptBuilder.Basic((0, 0)));

        PlayerItem item = Scan(workspace).Items.Single();

        Assert.Equal(multi ? "Multi" : "Yes", item.ScriptLabel);
        Assert.Equal(multi ? 2 : 1, PlayerFilter.AxisCountOf(item, null));
    }

    [Fact]
    public async Task The_sorter_keeps_variants_apart_and_ignores_other_versions() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/hand/Scene.mp4");
        workspace.WriteScript("Videos/hand/Scene.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("Videos/hand/Scene.pitch.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteVideo("Videos/kuchi/Scene.mp4");
        workspace.WriteScript("Videos/kuchi/Scene.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteVideo("Videos/Mixr.mp4");
        workspace.WriteScript("Videos/Mixr.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("Videos/Mixr.easy.funscript", ScriptBuilder.Basic((0, 0)));

        VideoSortPlan plan = await VideoScriptSorter.PlanAsync(new VideoSortSettings {
            VideoFolder = workspace.Path("Videos"),
            IncludeVideoSubfolders = true
        });

        ScriptAvailability Of(string relative) =>
            plan.Entries.Single(entry => Path.GetFullPath(entry.VideoPath) == Path.GetFullPath(workspace.Path(relative))).Availability;

        Assert.Equal(ScriptAvailability.MultiAxis, Of(@"Videos\hand\Scene.mp4"));
        Assert.Equal(ScriptAvailability.SingleAxis, Of(@"Videos\kuchi\Scene.mp4"));
        Assert.Equal(ScriptAvailability.SingleAxis, Of(@"Videos\Mixr.mp4"));
    }
}
