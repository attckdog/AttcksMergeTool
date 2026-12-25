using System.Diagnostics;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class LibraryIndexTests
{
    private static List<string> Names(Dictionary<string, FileStamp> files) =>
        [.. files.Keys.Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];

    [Fact]
    public void Read_answers_from_the_listing_without_looking_at_the_disk() {
        using var workspace = new TempWorkspace();
        string video = workspace.WriteVideo("Lib/A.mp4");
        workspace.WriteVideo("Lib/notes.txt");
        var index = LibraryIndex.InMemory();

        index.Refresh([workspace.Path("Lib")], recursive: true);
        File.Delete(video);

        // Only videos and scripts are kept, and the deleted one is still remembered.
        Assert.Equal(["A.mp4"], Names(index.Read(workspace.Path("Lib"), recursive: true)));
    }

    [Fact]
    public void A_check_lists_again_only_the_folders_that_changed() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Lib/One/A.mp4");
        workspace.WriteVideo("Lib/Two/B.mp4");
        var index = LibraryIndex.InMemory();

        index.Refresh([workspace.Path("Lib")], recursive: true);
        Assert.Equal(3, index.FoldersListed);

        index.Refresh([workspace.Path("Lib")], recursive: true);
        Assert.Equal(0, index.FoldersListed);

        workspace.WriteVideo("Lib/Two/C.mp4");
        File.Move(workspace.Path("Lib/One/A.mp4"), workspace.Path("Lib/One/Renamed.mp4"));
        index.Refresh([workspace.Path("Lib")], recursive: true);

        Assert.Equal(2, index.FoldersListed);
        Assert.Equal(["B.mp4", "C.mp4", "Renamed.mp4"], Names(index.Read(workspace.Path("Lib"), recursive: true)));
    }

    [Fact]
    public void New_and_removed_subfolders_are_noticed() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Lib/Old/A.mp4");
        var index = LibraryIndex.InMemory();
        index.Refresh([workspace.Path("Lib")], recursive: true);

        Directory.Delete(workspace.Path("Lib/Old"), recursive: true);
        workspace.WriteVideo("Lib/New/Deeper/B.mp4");
        index.Refresh([workspace.Path("Lib")], recursive: true);

        Assert.Equal(["B.mp4"], Names(index.Read(workspace.Path("Lib"), recursive: true)));
    }

    [Fact]
    public void A_full_refresh_lists_every_folder() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Lib/One/A.mp4");
        var index = LibraryIndex.InMemory();
        index.Refresh([workspace.Path("Lib")], recursive: true);

        index.Refresh([workspace.Path("Lib")], recursive: true, full: true);

        Assert.Equal(2, index.FoldersListed);
    }

    [Fact]
    public void The_index_survives_a_save_unless_the_extensions_change() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Lib/A.mp4");
        string path = workspace.Path("index.json");

        LibraryIndex index = LibraryIndex.Load(path, [".mp4"]);
        index.Refresh([workspace.Path("Lib")], recursive: true);
        index.Save();

        LibraryIndex again = LibraryIndex.Load(path, [".mp4"]);
        Assert.True(again.Covers(workspace.Path("Lib")));
        Assert.Equal(["A.mp4"], Names(again.Read(workspace.Path("Lib"), recursive: true)));

        again.Refresh([workspace.Path("Lib")], recursive: true);
        Assert.Equal(0, again.FoldersListed);

        Assert.False(LibraryIndex.Load(path, [".mp4", ".mkv"]).Covers(workspace.Path("Lib")));
    }

    [Fact]
    public void A_missing_folder_is_reported_and_its_listing_kept_for_when_it_returns() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Lib/A.mp4");
        var index = LibraryIndex.InMemory();
        index.Refresh([workspace.Path("Lib")], recursive: true);

        Directory.Move(workspace.Path("Lib"), workspace.Path("Away"));
        Assert.Equal([Path.GetFullPath(workspace.Path("Lib"))], index.Refresh([workspace.Path("Lib")], recursive: true));
        Assert.True(index.Covers(workspace.Path("Lib")));
    }

    [Fact]
    public void Folders_no_longer_asked_for_are_forgotten() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("One/A.mp4");
        workspace.WriteVideo("Two/B.mp4");
        var index = LibraryIndex.InMemory();
        index.Refresh([workspace.Path("One"), workspace.Path("Two")], recursive: true);

        index.Refresh([workspace.Path("One")], recursive: true);

        Assert.False(index.Covers(workspace.Path("Two")));
    }

    [Fact]
    public void Links_are_followed_but_a_link_back_up_the_tree_is_not_walked_forever() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Elsewhere/Linked.mp4");
        workspace.WriteVideo("Lib/A.mp4");
        Junction(workspace.Path("Lib/ToElsewhere"), workspace.Path("Elsewhere"));
        Junction(workspace.Path("Lib/Loop"), workspace.Path("Lib"));
        var index = LibraryIndex.InMemory();

        try {
            index.Refresh([workspace.Path("Lib")], recursive: true);

            Assert.Equal(["A.mp4", "Linked.mp4"], Names(index.Read(workspace.Path("Lib"), recursive: true)));
        } finally {
            // Removing a junction itself, not what it leads to; the workspace cannot walk a loop to delete it.
            Directory.Delete(workspace.Path("Lib/Loop"));
            Directory.Delete(workspace.Path("Lib/ToElsewhere"));
        }
    }

    private static void Junction(string link, string target) {
        using Process process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true
        })!;

        process.WaitForExit();
        Assert.True(Directory.Exists(link), "could not make a junction");
    }
}

public class PlayerLibraryIndexTests
{
    [Fact]
    public void The_saved_library_matches_a_fresh_scan() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/One.mp4");
        workspace.WriteVideo("Videos/Sub/Two.mp4");
        workspace.WriteScript("Scripts/Two.funscript", ScriptBuilder.Basic((0, 0)));
        workspace.WriteScript("Scripts/Two.roll.funscript", ScriptBuilder.Basic((0, 0)));

        var settings = new PlayerSettings { VideoFolders = [workspace.Path("Videos")], ScriptFolders = [workspace.Path("Scripts")] };
        var index = LibraryIndex.InMemory();

        Assert.Null(PlayerLibrary.Read(index, settings));

        PlayerLibrary.Refresh(index, settings);
        PlayerLibraryScan saved = PlayerLibrary.Read(index, settings)!;
        PlayerLibraryScan fresh = PlayerLibrary.Scan(settings);

        Assert.Equal(fresh.Items.Select(item => (item.VideoPath, item.ScriptLabel)), saved.Items.Select(item => (item.VideoPath, item.ScriptLabel)));
        Assert.Equal(["-", "Multi"], saved.Items.Select(item => item.ScriptLabel));
    }

    [Fact]
    public void Videos_in_a_script_folder_are_not_in_the_library() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Scripts/Stray.mp4");

        PlayerLibraryScan scan = PlayerLibrary.Refresh(LibraryIndex.InMemory(), new PlayerSettings { ScriptFolders = [workspace.Path("Scripts")] });

        Assert.Empty(scan.Items);
    }

    [Fact]
    public void Details_stamps_from_the_listing_match_stamps_from_the_disk() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/One.mp4");
        workspace.WriteScript("Videos/One.funscript", ScriptBuilder.Basic((0, 0)));

        PlayerLibraryScan scan = PlayerLibrary.Refresh(LibraryIndex.InMemory(), new PlayerSettings { VideoFolders = [workspace.Path("Videos")] });
        PlayerItem item = scan.Items[0];

        // Equal stamps keep every length already measured before this change.
        Assert.Equal(PlayerDetailsCache.StampOf(item), PlayerDetailsCache.StampOf(item, scan.Files));
    }
}
