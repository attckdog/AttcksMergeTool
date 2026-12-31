using System.Text.Json.Nodes;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class ScriptAxisMergerTests
{
    private static ScriptNameFixSettings Settings(TempWorkspace workspace) => new() { VideoFolders = [workspace.Path("Library")] };

    private static string Script(TempWorkspace workspace, string name, int lastMs = 1000, FunscriptMetadata? metadata = null) =>
        workspace.WriteScript("Library/" + name, new Funscript { Actions = ScriptBuilder.Basic((0, 0), (lastMs, 100)).Actions, Metadata = metadata });

    private static AxisMergePlan Find(TempWorkspace workspace) => ScriptAxisMerger.Find(Settings(workspace));

    private static AxisMergeResult Apply(TempWorkspace workspace, params AxisMergeCandidate[] candidates) =>
        ScriptAxisMerger.Apply(candidates, workspace.Path("Backups"));

    [Fact]
    public async Task Axis_files_move_into_the_main_script_and_the_originals_are_kept() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Library/Scene.mp4");
        string main = workspace.WriteScript("Library/Scene.funscript", new Funscript());
        // A field no class here knows, and text that should not turn into escapes.
        string original = """{"actions":[{"at":0,"pos":5},{"at":1000,"pos":95}],"custom":{"kept":true},"metadata":{"creator":"Ann","title":"ショタ","type":"basic"}}""";
        File.WriteAllText(main, original);
        string roll = Script(workspace, "Scene.roll.funscript", metadata: new FunscriptMetadata { Creator = "Bob", Tags = ["generated-motion"] });
        Script(workspace, "Scene.L1.funscript");
        string rollText = File.ReadAllText(roll);

        AxisMergeCandidate candidate = Assert.Single(Find(workspace).Candidates);
        Assert.False(candidate.NeedsReview);
        Assert.Empty(candidate.Warnings);
        Assert.Single(candidate.VideoPaths);

        AxisMergeResult result = Apply(workspace, candidate);

        Assert.Empty(result.Failures);
        Assert.Equal((1, 2), (result.ScriptsMerged, result.AxesMerged));
        Assert.Equal(["Scene.funscript"], Directory.GetFiles(workspace.Path("Library"), "*.funscript*").Select(Path.GetFileName));

        ScriptOverview overview = await ScriptAnalysis.LoadAsync(new SceneScripts("Scene", main, []));
        Assert.Equal(["L0", "L1", "R1"], overview.Tracks.Select(track => track.Axis));

        JsonNode merged = JsonNode.Parse(File.ReadAllText(main))!;
        Assert.True((bool)merged["custom"]!["kept"]!);
        Assert.Equal("Ann, Bob", (string?)merged["metadata"]!["creator"]);
        Assert.Equal("multiaxis", (string?)merged["metadata"]!["type"]);
        Assert.Equal("generated-motion", (string?)merged["metadata"]!["tags"]![0]);
        Assert.Contains("ショタ", File.ReadAllText(main));

        string backup = Path.Combine(result.BackupFolder!, "001");
        Assert.Equal(original, File.ReadAllText(Path.Combine(backup, "Scene.funscript")));
        Assert.Equal(rollText, File.ReadAllText(Path.Combine(backup, "Scene.roll.funscript")));
        Assert.Contains("Scene.roll.funscript", File.ReadAllText(Path.Combine(result.BackupFolder!, ScriptAxisMerger.LogFileName)));

        Assert.Empty(Find(workspace).Candidates);
    }

    [Fact]
    public void An_axis_file_in_another_folder_is_found_with_a_warning() {
        using var workspace = new TempWorkspace();
        Script(workspace, "main/Scene.funscript");
        Script(workspace, "axes/Scene.twist.funscript");

        AxisMergeCandidate candidate = Assert.Single(Find(workspace).Candidates);

        Assert.Equal("R0", Assert.Single(candidate.Axes).Axis);
        Assert.Contains("another folder", Assert.Single(candidate.Warnings));
    }

    [Fact]
    public void An_axis_file_two_scripts_could_own_is_left_alone() {
        using var workspace = new TempWorkspace();
        Script(workspace, "a/Scene.funscript");
        Script(workspace, "b/Scene.funscript");
        Script(workspace, "axes/Scene.twist.funscript");

        AxisMergePlan plan = Find(workspace);

        Assert.Empty(plan.Candidates);
        Assert.Contains("2 main scripts", Assert.Single(plan.Warnings));
    }

    [Fact]
    public void Variants_of_a_scene_each_get_the_axis_file_beside_them() {
        using var workspace = new TempWorkspace();
        foreach (string folder in new[] { "a", "b" }) {
            Script(workspace, $"{folder}/Scene.funscript");
            Script(workspace, $"{folder}/Scene.roll.funscript");
        }

        Assert.All(Find(workspace).Candidates, candidate =>
            Assert.Equal(Path.GetDirectoryName(candidate.MainPath), Path.GetDirectoryName(Assert.Single(candidate.Axes).Path)));
        Assert.Equal(2, Find(workspace).Candidates.Count);
    }

    [Fact]
    public void Files_that_may_not_belong_need_a_look() {
        using var workspace = new TempWorkspace();
        Script(workspace, "One 1080p.funscript");
        Script(workspace, "One.roll.funscript");
        Script(workspace, "Two.funscript", 600_000);
        Script(workspace, "Two.roll.funscript", 300_000);

        IReadOnlyList<AxisMergeCandidate> candidates = Find(workspace).Candidates;

        Assert.Equal(2, candidates.Count);
        Assert.All(candidates, candidate => Assert.True(candidate.NeedsReview));
        Assert.Contains("named a little differently", candidates[0].Warnings[0]);
        Assert.Contains("5:00 before", candidates[1].Warnings[0]);
    }

    [Fact]
    public void Valve_files_and_axes_already_inside_stay_as_they_are() {
        using var workspace = new TempWorkspace();
        string main = workspace.WriteScript("Library/Scene.funscript", ScriptBuilder.Basic((0, 0), (1000, 100)).WithAxis("roll", (0, 1), (900, 2)));
        Script(workspace, "Scene.roll.funscript");
        Script(workspace, "Scene.valve.funscript");
        Script(workspace, "Scene.pitch.funscript");
        Script(workspace, "Bare.valve.funscript");

        AxisMergePlan plan = Find(workspace);
        AxisMergeCandidate candidate = Assert.Single(plan.Candidates);

        Assert.Equal("R2", Assert.Single(candidate.Axes).Axis);
        Assert.Contains(candidate.Warnings, warning => warning.Contains("already has R1"));
        Assert.Contains(candidate.Warnings, warning => warning.Contains("Scene.valve.funscript stays"));
        Assert.Contains("Bare.valve", Assert.Single(plan.Warnings));

        Assert.Empty(Apply(workspace, candidate).Failures);
        Assert.True(workspace.Exists("Library/Scene.roll.funscript"));
        Assert.True(workspace.Exists("Library/Scene.valve.funscript"));
        Assert.False(workspace.Exists("Library/Scene.pitch.funscript"));
        Assert.Contains("\"roll\"", File.ReadAllText(main));
    }

    [Fact]
    public void A_main_script_that_cannot_be_read_is_not_touched() {
        using var workspace = new TempWorkspace();
        string main = Script(workspace, "Scene.funscript");
        File.WriteAllText(main, "{ not json");
        Script(workspace, "Scene.roll.funscript");

        AxisMergeCandidate candidate = Assert.Single(Find(workspace).Candidates);

        Assert.NotNull(candidate.Problem);
        Assert.Equal(0, Apply(workspace, candidate).ScriptsMerged);
        Assert.Equal("{ not json", File.ReadAllText(main));
    }

    [Fact]
    public void A_merge_that_fails_part_way_is_put_back() {
        using var workspace = new TempWorkspace();
        string main = Script(workspace, "Scene.funscript");
        string roll = Script(workspace, "Scene.roll.funscript");
        string twist = Script(workspace, "Scene.twist.funscript");
        string before = File.ReadAllText(main);
        AxisMergeCandidate candidate = Assert.Single(Find(workspace).Candidates);

        AxisMergeResult result;
        // Can be read and copied, but not deleted.
        using (new FileStream(twist, FileMode.Open, FileAccess.Read, FileShare.Read)) result = Apply(workspace, candidate);

        Assert.Single(result.Failures);
        Assert.Equal(0, result.ScriptsMerged);
        Assert.Equal(before, File.ReadAllText(main));
        Assert.True(File.Exists(roll));
        Assert.True(File.Exists(twist));
        Assert.False(File.Exists(main + ".merging"));
    }
}
