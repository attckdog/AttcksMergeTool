using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public sealed class LibraryCopiesTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();
    private readonly AppSettings _settings = new();

    public LibraryCopiesTests() {
        _settings.Player.VideoFolders = [_workspace.Path("Lib")];
        Video("A.mp4", 1);
        Video("Sub/[Ada] Copy.mp4", 1);
        Video("Same size.mp4", 2);
        Video("Shorter.mp4", 1, bytes: 4000);
    }

    public void Dispose() => _workspace.Dispose();

    private string Video(string path, int seed, int bytes = 5000) {
        var content = new byte[bytes];
        new Random(seed).NextBytes(content);
        string full = Path.GetFullPath(_workspace.Path("Lib/" + path));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
        return full;
    }

    private VideoLibrary NewLibrary(VideoFingerprints? hashes = null) => new(() => _settings, () => { }, PlayerDetailsCache.InMemory(), indexPath: null, hashes);

    private static string[] Names(VideoLibrary library, LibraryCategory category) => [.. library.Query(category, new PlayerFilter()).Select(item => item.Name)];

    private static async Task ScanAsync(VideoLibrary library, int copies) {
        await library.ScanAsync(full: true);
        for (int i = 0; i < 200 && library.CopyCount != copies; i++) await Task.Delay(25);
        Assert.Equal(copies, library.CopyCount);
    }

    [Fact]
    public async Task Only_one_of_two_videos_that_are_the_same_is_shown() {
        using VideoLibrary library = NewLibrary();
        await ScanAsync(library, copies: 1);

        Assert.Equal(["A", "Same size", "Shorter"], Names(library, LibraryCategory.All));
        Assert.Equal(3, library.CountOf(LibraryCategory.All));
        Assert.DoesNotContain("[Ada] Copy", Names(library, new LibraryCategory(LibraryCategoryKind.RecentlyAdded)));
        Assert.EndsWith("[Ada] Copy.mp4", Assert.Single(library.CopiesOf(library.Items.Single(item => item.Name == "A"))));

        // Still there for a playlist, or for the player to find.
        Assert.Equal(4, library.Items.Count);
    }

    [Fact]
    public async Task The_copy_with_a_script_is_the_one_shown() {
        _workspace.WriteScript("Lib/Sub/[Ada] Copy.funscript", ScriptBuilder.Basic((0, 0), (1000, 100)));
        using VideoLibrary library = NewLibrary();
        await ScanAsync(library, copies: 1);

        Assert.Equal(["Same size", "Shorter", "[Ada] Copy"], Names(library, LibraryCategory.All));
    }

    [Fact]
    public async Task A_copy_shows_where_the_user_put_it() {
        string a = Path.GetFullPath(_workspace.Path("Lib/A.mp4")), copy = Path.GetFullPath(_workspace.Path("Lib/Sub/[Ada] Copy.mp4"));
        _settings.Player.Playlists = [new Playlist { Name = "Both", Videos = [copy, a] }];
        _settings.Player.Tags = [new Playlist { Name = "Both", Videos = [copy, a] }, new Playlist { Name = "One", Videos = [copy] }, new Playlist { Name = "Other", Videos = [a] }];
        _settings.Player.Favorites = [a];
        using VideoLibrary library = NewLibrary();
        await ScanAsync(library, copies: 1);

        Assert.Equal(["[Ada] Copy", "A"], Names(library, new LibraryCategory(LibraryCategoryKind.Playlist, "Both")));
        Assert.Equal(["A"], Names(library, new LibraryCategory(LibraryCategoryKind.Tag, "Both")));
        Assert.Equal(["[Ada] Copy"], Names(library, new LibraryCategory(LibraryCategoryKind.Tag, "One")));
    }

    [Fact]
    public async Task All_are_shown_when_that_is_turned_off() {
        _settings.Player.HideCopies = false;
        using VideoLibrary library = NewLibrary();
        await ScanAsync(library, copies: 0);

        Assert.Equal(4, library.CountOf(LibraryCategory.All));
    }

    [Fact]
    public async Task Hashes_are_kept_and_dropped_when_the_file_changes() {
        string path = _workspace.Path("hashes.json");
        using (VideoLibrary library = NewLibrary(VideoFingerprints.Load(path))) await ScanAsync(library, copies: 1);

        VideoFingerprints saved = VideoFingerprints.Load(path);
        var file = new FileInfo(_workspace.Path("Lib/A.mp4"));
        var stamp = new FileStamp(file.Length, file.LastWriteTimeUtc.Ticks);
        Assert.NotNull(saved.Get(file.FullName, stamp));
        Assert.Null(saved.Get(file.FullName, stamp with { WriteTicks = 1 }));

        // Known from the start, without reading them again.
        using VideoLibrary again = NewLibrary(saved);
        await again.ScanAsync(full: true);
        Assert.Equal(1, again.CopyCount);
    }
}
