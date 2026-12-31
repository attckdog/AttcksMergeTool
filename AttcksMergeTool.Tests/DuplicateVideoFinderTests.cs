using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public sealed class DuplicateVideoFinderTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();
    private readonly PlayerSettings _player = new();

    public void Dispose() => _workspace.Dispose();

    private string Video(string path, int seed, int bytes = 5_000_000, int? changedAt = null) {
        var content = new byte[bytes];
        new Random(seed).NextBytes(content);
        if (changedAt is { } at) content[at] ^= 1;

        string full = Path.GetFullPath(_workspace.Path(path));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
        return full;
    }

    private string Script(string path, int top = 100) =>
        Path.GetFullPath(_workspace.WriteScript(path, ScriptBuilder.Basic((0, 0), (1000, top))));

    private string[] Folders => [_workspace.Path("Lib")];

    private string Root => _workspace.Path("History");

    private async Task<IReadOnlyList<DuplicateGroup>> FindAsync() =>
        (await DuplicateVideoFinder.FindAsync(new ScriptNameFixSettings { VideoFolders = [.. Folders], IncludeSubfolders = true }, _player)).Groups;

    private IReadOnlyList<DuplicateCandidate> Plan(DuplicateGroup group) =>
        DuplicateVideoFinder.Plan(group, group.Videos[0], group.Videos.Skip(1), _player, Folders);

    private async Task RemoveAsync(IReadOnlyList<DuplicateCandidate> candidates) {
        string run = OperationHistory.NewRun(Root);

        for (int i = 0; i < candidates.Count; i++) {
            await DuplicateVideoFinder.RemoveAsync(candidates[i], run, i + 1);
            DuplicateVideoFinder.TakeOver(candidates[i], _player, run, i + 1);
        }
    }

    private UndoResult Undo() {
        OperationRun run = OperationHistory.Load(Root)[0];
        return OperationHistory.Undo(run, run.Items, _player);
    }

    private string[] LibraryFiles() => [.. Directory.GetFiles(_workspace.Path("Lib"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task Only_videos_with_the_same_content_are_found() {
        Video("Lib/A.mp4", 1);
        Video("Lib/Sub/B.mp4", 1);
        Video("Lib/Other.mp4", 2);
        Video("Lib/Short.mp4", 1, bytes: 400);
        Video("Lib/Short copy.mp4", 1, bytes: 400);

        IReadOnlyList<DuplicateGroup> groups = await FindAsync();

        Assert.Equal([["A", "B"], ["Short", "Short copy"]], groups.Select(group => group.Videos.Select(video => video.Name).ToArray()).ToArray());
    }

    [Fact]
    public async Task A_difference_the_search_misses_stops_the_removal() {
        Video("Lib/A.mp4", 1, bytes: 9_000_000);
        string other = Video("Lib/B.mp4", 1, bytes: 9_000_000, changedAt: 2_000_000);

        DuplicateCandidate candidate = Assert.Single(Plan(Assert.Single(await FindAsync())));
        await Assert.ThrowsAsync<IOException>(() => DuplicateVideoFinder.RemoveAsync(candidate, OperationHistory.NewRun(Root), 1));

        Assert.True(File.Exists(other));
        Assert.Empty(OperationHistory.Load(Root));
    }

    [Fact]
    public async Task A_different_script_becomes_an_alternate_and_stays_and_all_of_it_can_be_undone() {
        string keep = Video("Lib/A.mp4", 1);
        string gone = Video("Lib/B.mp4", 1);
        Script("Lib/A.funscript");
        string different = Script("Lib/B.funscript", top: 60);
        _player.Playlists = [new Playlist { Name = "One", Videos = ["x", gone, "y"] }, new Playlist { Name = "Both", Videos = [gone, keep] }];
        _player.Tags = [new Playlist { Name = "T", Videos = [gone] }];
        _player.Favorites = [keep];
        _player.DeleteFlags = [gone];
        string[] before = LibraryFiles();

        DuplicateGroup group = Assert.Single(await FindAsync());
        DuplicateCandidate candidate = Assert.Single(Plan(group));
        Assert.Equal(gone, candidate.Remove.VideoPath);
        Assert.Equal([different], candidate.Alternates);
        Assert.Empty(candidate.Scripts);

        await RemoveAsync([candidate]);

        Assert.False(File.Exists(gone));
        Assert.True(File.Exists(different));
        Assert.True(_player.HasAlternate("A", different));
        Assert.Equal(["x", keep, "y"], _player.Playlists[0].Videos);
        Assert.Equal([keep], _player.Playlists[1].Videos);
        Assert.Equal([keep], _player.Tags[0].Videos);
        Assert.Empty(_player.DeleteFlags);
        Assert.Single(Directory.GetFiles(_workspace.Path(DuplicateVideoFinder.HoldingFolderName), "B.mp4", SearchOption.AllDirectories));
        Assert.Empty(await FindAsync());

        UndoResult undo = Undo();

        Assert.Empty(undo.Failures);
        Assert.Equal(before, LibraryFiles());
        Assert.False(_player.HasAlternate("A", different));
        Assert.Equal(["x", gone, "y"], _player.Playlists[0].Videos);
        Assert.Equal([gone, keep], _player.Playlists[1].Videos.Order(StringComparer.Ordinal).Reverse());
        Assert.Equal([gone], _player.Tags[0].Videos);
        Assert.Equal([gone], _player.DeleteFlags);
        Assert.False(Directory.Exists(_workspace.Path(DuplicateVideoFinder.HoldingFolderName)));
    }

    [Fact]
    public async Task The_same_script_goes_with_the_copy_even_when_saved_differently() {
        Video("Lib/A.mp4", 1);
        Video("Lib/B.mp4", 1);
        string mine = Script("Lib/A.funscript");
        string same = Script("Lib/B.funscript");
        File.AppendAllText(same, "\n\n");
        Assert.NotEqual(File.ReadAllBytes(mine).Length, File.ReadAllBytes(same).Length);

        DuplicateCandidate candidate = Assert.Single(Plan(Assert.Single(await FindAsync())));

        Assert.Empty(candidate.Alternates);
        Assert.Equal([same], candidate.Scripts);

        await RemoveAsync([candidate]);
        Assert.False(File.Exists(same));
        Assert.Empty(Undo().Failures);
        Assert.True(File.Exists(same));
    }

    [Fact]
    public async Task A_script_two_copies_share_is_linked_once_and_kept() {
        Video("Lib/A.mp4", 1);
        Video("Lib/X/B.mp4", 1);
        Video("Lib/Y/B.mp4", 1);
        Script("Lib/A.funscript");
        Script("Lib/A.roll.funscript");
        string shared = Script("Lib/X/B.funscript", top: 60);

        IReadOnlyList<DuplicateCandidate> plan = Plan(Assert.Single(await FindAsync()));

        Assert.Equal([shared], plan.SelectMany(candidate => candidate.Alternates));
        Assert.Empty(plan.SelectMany(candidate => candidate.Scripts));

        await RemoveAsync(plan);
        Assert.True(File.Exists(shared));
    }

    [Fact]
    public async Task A_script_a_copy_left_alone_or_another_video_uses_is_not_taken() {
        Video("Lib/A.mp4", 1);
        Video("Lib/X/B.mp4", 1);
        Video("Lib/Y/B.mp4", 1);
        Script("Lib/A.funscript");
        Script("Lib/A.roll.funscript");
        Script("Lib/X/B.funscript");

        DuplicateGroup group = Assert.Single(await FindAsync());
        PlayerItem one = group.Videos.Single(video => video.VideoPath.Contains($"{Path.DirectorySeparatorChar}X{Path.DirectorySeparatorChar}"));

        Assert.Empty(DuplicateVideoFinder.Plan(group, group.Videos[0], [one], _player, Folders).Single().Scripts);
        Assert.Single(Plan(group).SelectMany(candidate => candidate.Scripts));

        // The same name, but not the same video.
        Video("Lib/Z/B.mp4", 9);
        Assert.Empty(Plan(Assert.Single(await FindAsync())).SelectMany(candidate => candidate.Scripts));
    }

    [Fact]
    public async Task Videos_of_one_name_keep_the_script_they_share() {
        Video("Lib/A.mp4", 1);
        Video("Lib/Sub/A.mp4", 1);
        string script = Script("Lib/Sub/A.funscript");

        IReadOnlyList<DuplicateCandidate> plan = Plan(Assert.Single(await FindAsync()));
        await RemoveAsync(plan);

        Assert.True(File.Exists(script));
        PlayerItem left = Assert.Single(PlayerLibrary.Scan(new PlayerSettings { VideoFolders = [.. Folders], IncludeSubfolders = true }).Items);
        Assert.Equal(script, left.Scene?.MainScriptPath);
    }

    [Fact]
    public async Task The_copy_with_most_axes_is_kept_then_the_one_in_a_playlist() {
        Video("Lib/A.mp4", 1);
        string rich = Video("Lib/Deep/B.mp4", 1);
        Script("Lib/A.funscript");
        Script("Lib/Deep/B.funscript");
        Script("Lib/Deep/B.roll.funscript");
        Video("Lib/C.mp4", 2);
        string listed = Video("Lib/Deep/D.mp4", 2);
        _player.Playlists = [new Playlist { Name = "P", Videos = [listed] }];

        Assert.Equal([rich, listed], (await FindAsync()).Select(group => group.Videos[0].VideoPath).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_script_that_cannot_be_read_is_never_taken_for_a_copy() {
        Video("Lib/A.mp4", 1);
        Video("Lib/B.mp4", 1);
        File.WriteAllText(_workspace.Path("Lib/A.funscript"), "not a script");
        File.WriteAllText(_workspace.Path("Lib/B.funscript"), "not a script");

        Assert.Single(Assert.Single(Plan(Assert.Single(await FindAsync()))).Alternates);
    }

    [Fact]
    public async Task A_copy_in_use_is_left_with_its_script_and_record() {
        Video("Lib/A.mp4", 1);
        string gone = Video("Lib/B.mp4", 1);
        Script("Lib/A.funscript");
        string script = Script("Lib/B.funscript");
        DuplicateCandidate candidate = Assert.Single(Plan(Assert.Single(await FindAsync())));

        // The video moves, and then its script cannot: both go back.
        using (File.Open(script, FileMode.Open, FileAccess.Read, FileShare.Read)) {
            await Assert.ThrowsAsync<IOException>(() => DuplicateVideoFinder.RemoveAsync(candidate, OperationHistory.NewRun(Root), 1));
        }

        Assert.True(File.Exists(gone));
        Assert.True(File.Exists(script));
        Assert.True(Assert.Single(OperationHistory.Load(Root)[0].Items).Undone);
        Assert.False(Directory.Exists(_workspace.Path(DuplicateVideoFinder.HoldingFolderName)));
    }

    [Theory]
    [InlineData(@"N:\SR6\Videos\a\b.mp4", @"N:\SR6\Removed Duplicates")]
    [InlineData(@"D:\Homework\New folder\x.mp4", @"D:\Homework\Removed Duplicates")]
    [InlineData(@"N:\Videos 2\x.mp4", @"N:\Videos 2\Removed Duplicates")]
    [InlineData(@"E:\All\x.mp4", null)]
    public void Removed_copies_go_beside_the_library_on_the_same_drive(string video, string? expected) =>
        Assert.Equal(expected, DuplicateVideoFinder.HoldingFolderFor(video, [@"N:\SR6\Videos", @"N:\SR6\Scripts\", @"D:\Homework\New folder", @"D:\Homework\New folder\scripts", @"E:\"]));
}
