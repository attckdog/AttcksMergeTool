using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class ScriptNameFixerTests
{
    private static ScriptNameFixSettings Settings(TempWorkspace workspace, params string[] skip) => new() {
        VideoFolders = [workspace.Path("Videos")],
        ScriptFolders = [workspace.Path("Scripts")],
        SkipFolders = [.. skip.Select(workspace.Path)]
    };

    private static void Script(TempWorkspace workspace, string relative) => workspace.WriteScript(relative, ScriptBuilder.Basic((0, 0), (500, 100)));

    [Theory]
    [InlineData("[AidenHet] Fluorite \u2013 Caught You Staring", "[AidenHet] Fluorite - Caught You Staring", NameMatchKind.Punctuation)]
    [InlineData("VaM - Drive_1080p60FPS_FLAT", "VaM - Drive", NameMatchKind.Tags)]
    [InlineData("Kissx Comp AV1", "KissX comp", NameMatchKind.Tags)]
    [InlineData("[DA LUAN JIANG] \u4E09\u4E0A\u60A0\u4E9A - \u526F\u672C", "[DA LUAN JIANG] \u4E09\u4E0A\u60A0\u4E9A", NameMatchKind.Tags)]
    [InlineData("I Attack The Glans For 10 Minutes [AV1-10bit]", "I Attack The Glans For 10 Minutes", NameMatchKind.Tags)]
    [InlineData("Cock sucking amateur beauty", "Cock sucking amateur beauty - XVIDEOS.COM", NameMatchKind.Tags)]
    [InlineData("Lucy Cosplay JOI (TheChillPanda)", "Lucy Cosplay JOI {TheChillPanda} DEMO", NameMatchKind.Extended)]
    [InlineData("\uFF7C\uFF6E\uFF80lp tw", "\u30B7\u30E7\u30BFlp tw", NameMatchKind.Punctuation)]
    public void Close_names_are_recognised(string video, string script, NameMatchKind kind) =>
        Assert.Equal(kind, ScriptNameFixer.Compare(ScriptNameFixer.Words.Of(video), ScriptNameFixer.Words.Of(script))?.Kind);

    [Theory]
    [InlineData("Scene One", "Scene Two")]
    [InlineData("Shopping Time", "Quality Assurance - Episode 2")]
    public void Different_names_are_not(string video, string script) {
        var match = ScriptNameFixer.Compare(ScriptNameFixer.Words.Of(video), ScriptNameFixer.Words.Of(script));
        Assert.True(match is null || match.Value.Score < ScriptNameFixer.MinimumScore, $"{match}");
    }

    [Fact]
    public void A_free_script_is_renamed_with_its_axis_files() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene 1080p.mp4");
        Script(workspace, "Scripts/Scene.funscript");
        Script(workspace, "Scripts/Scene.roll.funscript");
        Script(workspace, "Scripts/Scene.valve.funscript");

        NameFixCandidate candidate = Assert.Single(ScriptNameFixer.Find(Settings(workspace)).Candidates);

        Assert.False(candidate.IsCopy);
        Assert.Equal(["Scene 1080p.funscript", "Scene 1080p.roll.funscript", "Scene 1080p.valve.funscript"],
            candidate.Renames.Select(rename => Path.GetFileName(rename.To)));

        string log = workspace.Path("renames.csv");
        NameFixResult result = ScriptNameFixer.Apply([candidate], log);

        Assert.Equal(3, result.FilesRenamed);
        Assert.True(workspace.Exists("Scripts/Scene 1080p.roll.funscript"));
        Assert.False(workspace.Exists("Scripts/Scene.funscript"));
        Assert.Equal(4, File.ReadAllLines(log).Length);

        // Now paired, so nothing is left to suggest.
        Assert.Empty(ScriptNameFixer.Find(Settings(workspace)).Candidates);
        Assert.Equal("Multi", PlayerLibrary.Scan(new PlayerSettings { VideoFolders = [workspace.Path("Videos")], ScriptFolders = [workspace.Path("Scripts")] }).Items.Single().ScriptLabel);
    }

    [Fact]
    public void A_script_another_video_uses_is_copied_not_renamed() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene Short.mp4");
        workspace.WriteVideo("Videos/Scene Short 60fps.mp4");
        Script(workspace, "Scripts/Scene Short.funscript");

        NameFixCandidate candidate = Assert.Single(ScriptNameFixer.Find(Settings(workspace)).Candidates);

        Assert.Equal("Scene Short", candidate.CopyFor);
        ScriptNameFixer.Apply([candidate], null);

        Assert.True(workspace.Exists("Scripts/Scene Short.funscript"));
        Assert.True(workspace.Exists("Scripts/Scene Short 60fps.funscript"));
    }

    [Fact]
    public void A_script_in_use_is_only_offered_for_a_near_identical_name() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene.mp4");
        workspace.WriteVideo("Videos/Scene Extended Cut.mp4");
        Script(workspace, "Scripts/Scene.funscript");

        Assert.Empty(ScriptNameFixer.Find(Settings(workspace)).Candidates);
    }

    [Fact]
    public void Another_version_of_a_scripted_video_is_not_free() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Mixr.mp4");
        workspace.WriteVideo("Videos/Mixr easy.mp4");
        Script(workspace, "Scripts/Mixr.funscript");
        Script(workspace, "Scripts/Mixr.easy.funscript");

        // Mixr.easy belongs with Mixr, so it is not offered to "Mixr easy" as a rename.
        Assert.DoesNotContain(ScriptNameFixer.Find(Settings(workspace)).Candidates, candidate => !candidate.IsCopy);
    }

    [Fact]
    public void Skipped_folders_are_left_out() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/ToScript/Scene 1080p.mp4");
        Script(workspace, "Scripts/Scene.funscript");

        NameFixPlan plan = ScriptNameFixer.Find(Settings(workspace, "Videos/ToScript"));

        Assert.Empty(plan.Candidates);
        Assert.Equal(0, plan.UnscriptedNames);
    }

    [Fact]
    public void A_name_taken_after_the_search_stops_that_rename_whole() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene 1080p.mp4");
        Script(workspace, "Scripts/Scene.funscript");
        Script(workspace, "Scripts/Scene.roll.funscript");

        NameFixCandidate candidate = Assert.Single(ScriptNameFixer.Find(Settings(workspace)).Candidates);
        Assert.Null(candidate.Conflict);

        // Something else takes one of the new names before the rename is made.
        File.WriteAllText(workspace.Path("Scripts/Scene 1080p.roll.funscript"), "{}");
        NameFixResult result = ScriptNameFixer.Apply([candidate], null);

        Assert.Single(result.Failures);
        Assert.Equal(0, result.FilesRenamed);
        Assert.True(workspace.Exists("Scripts/Scene.funscript"));
        Assert.True(workspace.Exists("Scripts/Scene.roll.funscript"));
    }

    [Fact]
    public void Two_equally_good_scripts_are_both_offered() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Rikolo_FF_3some_Full.mp4");
        Script(workspace, "Scripts/Rikolo_FF_3some_Full_SCARLET.funscript");
        Script(workspace, "Scripts/Rikolo_FF_3some_Full_TIFA.funscript");

        List<NameFixCandidate> candidates = [.. ScriptNameFixer.Find(Settings(workspace)).Candidates];

        Assert.Equal(2, candidates.Count);
        Assert.Equal(candidates[0].Score, candidates[1].Score);
    }
}
