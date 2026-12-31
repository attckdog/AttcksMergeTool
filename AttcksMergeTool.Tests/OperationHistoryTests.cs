using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class OperationHistoryTests
{
    private static readonly PlayerSettings NoLinks = new();

    private static string Script(TempWorkspace workspace, string path, int moves = 3) =>
        Path.GetFullPath(workspace.WriteScript(path, ScriptBuilder.Basic([.. Enumerable.Range(0, moves).Select(i => (i * 500, i % 2 * 100))])));

    private static ScriptNameFixSettings Folders(TempWorkspace workspace) => new() {
        VideoFolders = [workspace.Path("Videos")],
        ScriptFolders = [workspace.Path("Scripts")]
    };

    private static string Root(TempWorkspace workspace) => workspace.Path("History");

    private static OperationRun Latest(TempWorkspace workspace) => OperationHistory.Load(Root(workspace))[0];

    private static UndoResult UndoLatest(TempWorkspace workspace, PlayerSettings? player = null) =>
        OperationHistory.Undo(Latest(workspace), Latest(workspace).Items, player ?? NoLinks);

    /// <summary>Every script outside the history, with its content.</summary>
    private static Dictionary<string, string> Snapshot(TempWorkspace workspace) =>
        new[] { "Videos", "Scripts" }.Select(workspace.Path).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            .ToDictionary(path => path, File.ReadAllText);

    private static void Merge(TempWorkspace workspace) =>
        Assert.Empty(ScriptAxisMerger.Apply(ScriptAxisMerger.Find(Folders(workspace)).Candidates, Root(workspace)).Failures);

    [Fact]
    public void A_merge_is_undone_exactly_and_keeps_the_merged_script() {
        using var workspace = new TempWorkspace();
        Script(workspace, "Scripts/A, with comma.funscript");
        Script(workspace, "Scripts/A, with comma.roll.funscript");
        Script(workspace, "Scripts/B.funscript");
        Script(workspace, "Scripts/B.twist.funscript");
        var before = Snapshot(workspace);

        Merge(workspace);
        Assert.Equal(2, Snapshot(workspace).Count);

        OperationRun run = Latest(workspace);
        Assert.Equal(OperationKind.MergeAxes, run.Kind);
        Assert.Equal(["A, with comma", "B"], run.Items.Select(item => item.Name));

        Assert.Equal(2, UndoLatest(workspace).Undone);
        Assert.Equal(before, Snapshot(workspace));
        Assert.True(File.Exists(Path.Combine(run.Folder, "001", "Merged", "A, with comma.funscript")));
        Assert.Equal(2, Latest(workspace).UndoneCount);
        Assert.Equal(0, UndoLatest(workspace).Undone);
    }

    [Fact]
    public void One_script_of_a_run_can_be_undone() {
        using var workspace = new TempWorkspace();
        foreach (string name in new[] { "A", "B" }) {
            Script(workspace, $"Scripts/{name}.funscript");
            Script(workspace, $"Scripts/{name}.roll.funscript");
        }
        Merge(workspace);

        OperationHistory.Undo(Latest(workspace), [Latest(workspace).Items[1]], NoLinks);

        Assert.False(workspace.Exists("Scripts/A.roll.funscript"));
        Assert.True(workspace.Exists("Scripts/B.roll.funscript"));
        Assert.Equal([false, true], Latest(workspace).Items.Select(item => item.Undone));
    }

    [Fact]
    public void A_script_changed_or_moved_since_the_merge_is_left_alone() {
        using var workspace = new TempWorkspace();
        string edited = Script(workspace, "Scripts/A.funscript");
        Script(workspace, "Scripts/A.roll.funscript");
        string moved = Script(workspace, "Scripts/B.funscript");
        Script(workspace, "Scripts/B.roll.funscript");
        Merge(workspace);

        File.SetLastWriteTime(edited, DateTime.Now.AddHours(1));
        File.Move(moved, moved + ".elsewhere");
        var before = Snapshot(workspace);

        UndoResult result = UndoLatest(workspace);

        Assert.Equal(0, result.Undone);
        Assert.Equal(2, result.Failures.Count);
        Assert.Equal(before, Snapshot(workspace));
    }

    [Fact]
    public void An_undo_that_fails_part_way_puts_everything_back() {
        using var workspace = new TempWorkspace();
        string main = Script(workspace, "Scripts/A.funscript");
        Script(workspace, "Scripts/A.roll.funscript");
        Merge(workspace);
        var before = Snapshot(workspace);

        UndoResult result;
        using (new FileStream(main, FileMode.Open, FileAccess.Read, FileShare.Read)) result = UndoLatest(workspace);

        Assert.Single(result.Failures);
        Assert.Equal(before, Snapshot(workspace));
        Assert.Equal(1, UndoLatest(workspace).Undone);
    }

    [Fact]
    public void A_merge_that_failed_is_not_listed_as_done() {
        using var workspace = new TempWorkspace();
        Script(workspace, "Scripts/A.funscript");
        string roll = Script(workspace, "Scripts/A.roll.funscript");
        AxisMergeCandidate candidate = Assert.Single(ScriptAxisMerger.Find(Folders(workspace)).Candidates);

        using (new FileStream(roll, FileMode.Open, FileAccess.Read, FileShare.Read)) ScriptAxisMerger.Apply([candidate], Root(workspace));

        Assert.True(Assert.Single(Latest(workspace).Items).Undone);
    }

    [Fact]
    public void Renames_and_copies_are_undone() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Alpha Night 1080p.mp4");
        workspace.WriteVideo("Videos/Bravo Morning.mp4");
        workspace.WriteVideo("Videos/Bravo Morning 1080p.mp4");
        Script(workspace, "Scripts/Alpha Night.funscript");
        Script(workspace, "Scripts/Alpha Night.roll.funscript");
        Script(workspace, "Scripts/Bravo Morning.funscript");
        var before = Snapshot(workspace);

        Assert.Equal(2, ScriptNameFixer.Apply(ScriptNameFixer.Find(Folders(workspace)).Candidates, OperationHistory.NewRun(Root(workspace))).ScriptsRenamed);
        Assert.Equal(["Copy", "Rename"], Latest(workspace).Items.Select(item => item.Action).Order());

        Assert.Equal(2, UndoLatest(workspace).Undone);
        Assert.Equal(before, Snapshot(workspace));
    }

    [Fact]
    public void A_copy_edited_since_is_not_deleted() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Bravo Morning.mp4");
        workspace.WriteVideo("Videos/Bravo Morning 1080p.mp4");
        Script(workspace, "Scripts/Bravo Morning.funscript");
        ScriptNameFixer.Apply(ScriptNameFixer.Find(Folders(workspace)).Candidates, OperationHistory.NewRun(Root(workspace)));
        Script(workspace, "Scripts/Bravo Morning 1080p.funscript", moves: 9);

        Assert.Equal(0, UndoLatest(workspace).Undone);
        Assert.True(workspace.Exists("Scripts/Bravo Morning 1080p.funscript"));
    }

    [Fact]
    public void Alternates_are_unlinked() {
        using var workspace = new TempWorkspace();
        var player = new PlayerSettings();
        player.AddAlternate("Scene", @"C:\s\Take.funscript");
        player.AddAlternate("Other", @"C:\s\Take.funscript");
        OperationHistory.LogAlternates(OperationHistory.NewRun(Root(workspace)), [player.Alternates[0]]);

        Assert.Equal("Take", Assert.Single(Latest(workspace).Items).Name);
        Assert.Equal(1, UndoLatest(workspace, player).Undone);
        Assert.Equal("Other", Assert.Single(player.Alternates).Video);
    }

    [Fact]
    public void Runs_moved_from_beside_the_app_can_still_be_undone() {
        using var workspace = new TempWorkspace();
        Script(workspace, "Scripts/A.funscript");
        Script(workspace, "Scripts/A.roll.funscript");
        var before = Snapshot(workspace);
        string old = workspace.Path("Script Backups");
        ScriptAxisMerger.Apply(ScriptAxisMerger.Find(Folders(workspace)).Candidates, old);

        Assert.Equal(1, OperationHistory.MoveOld(old, Root(workspace)));
        Assert.False(Directory.Exists(old));

        Assert.Equal(1, UndoLatest(workspace).Undone);
        Assert.Equal(before, Snapshot(workspace));
    }

    [Fact]
    public void Moving_leaves_what_is_not_a_run() {
        using var workspace = new TempWorkspace();
        string mine = Script(workspace, "Script Backups/My own/Keep.funscript");

        Assert.Equal(0, OperationHistory.MoveOld(workspace.Path("Script Backups"), Root(workspace)));
        Assert.True(File.Exists(mine));
    }
}
