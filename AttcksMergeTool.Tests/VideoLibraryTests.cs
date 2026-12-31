using System.Drawing;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public sealed class VideoLibraryTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();
    private readonly AppSettings _settings = new();
    private readonly VideoLibrary _library;
    private int _saves;

    public VideoLibraryTests() {
        foreach (string name in new[] { "[Ada] One.mp4", "(ada) Two.mp4", "[Bob] Three.mp4", "Four.mp4", "[1080p] Five.mp4" }) _workspace.WriteVideo(name);
        _workspace.WriteScript("Four.funscript", ScriptBuilder.Basic((0, 0), (1000, 100)));
        _workspace.WriteScript("Four.easy.funscript", ScriptBuilder.Basic((0, 0), (1000, 50)));

        _settings.Player.VideoFolders = [_workspace.Root];
        _library = new VideoLibrary(() => _settings, () => _saves++, PlayerDetailsCache.InMemory(), indexPath: null);
    }

    public void Dispose() {
        _library.Dispose();
        _workspace.Dispose();
    }

    private PlayerItem Item(string name) => _library.Items.Single(item => item.Name == name);

    private static string[] Names(IEnumerable<PlayerItem> items) => [.. items.Select(item => item.Name)];

    [Fact]
    public async Task Authors_come_from_the_file_names_whatever_their_case_and_only_with_several_videos() {
        await _library.ScanAsync(full: true);

        (string name, int count) = Assert.Single(_library.Authors);
        Assert.Equal("ada", name, ignoreCase: true);
        Assert.Equal(2, count);

        Assert.Equal(["(ada) Two", "[Ada] One"], Names(_library.Query(new LibraryCategory(LibraryCategoryKind.Author, "ADA"), new PlayerFilter())));
        Assert.Empty(_library.AuthorsOf(Item("[1080p] Five")));
    }

    [Fact]
    public async Task A_search_looks_in_names_authors_and_tags() {
        await _library.ScanAsync(full: true);
        _settings.Player.Tags.Add(new Playlist { Name = "Slow", Videos = [Item("Four").VideoPath] });
        _library.Edited();

        Assert.Equal(["Four"], Names(_library.Query(LibraryCategory.All, new PlayerFilter { Text = "slow fo" })));
        Assert.Equal(["[Bob] Three"], Names(_library.Query(LibraryCategory.All, new PlayerFilter { Text = "bob" })));
        Assert.Equal(["Slow"], _library.TagsOf(Item("Four")));
        Assert.Equal(1, _library.CountOf(new LibraryCategory(LibraryCategoryKind.Tag, "slow")));
    }

    [Fact]
    public async Task A_playlist_keeps_its_own_order_and_leaves_out_what_is_not_in_the_library() {
        await _library.ScanAsync(full: true);
        _settings.Player.Playlists.Add(new Playlist { Name = "Mix", Videos = [Item("Four").VideoPath, @"Z:\gone.mp4", Item("(ada) Two").VideoPath] });
        _library.Edited();

        var mix = new LibraryCategory(LibraryCategoryKind.Playlist, "Mix");

        Assert.Equal(["Four", "(ada) Two"], Names(_library.Query(mix, new PlayerFilter { Sort = PlayerSort.Name })));
        Assert.Empty(_library.Query(new LibraryCategory(LibraryCategoryKind.Playlist, "Other"), new PlayerFilter()));
    }

    [Fact]
    public async Task Favorites_and_delete_flags_are_saved_and_shown() {
        await _library.ScanAsync(full: true);
        int changes = 0;
        _library.Changed += () => changes++;

        _library.SetFavorite([Item("Four"), Item("[Bob] Three")], on: true);
        _library.SetFlagged([Item("Four")], on: true);
        _library.SetFavorite([Item("Four")], on: false);

        Assert.Equal(["[Bob] Three"], Names(_library.Query(LibraryCategory.Favorites, new PlayerFilter())));
        Assert.Equal(["Four"], Names(_library.Doomed()));
        Assert.Equal([Item("[Bob] Three").VideoPath], _settings.Player.Favorites);
        Assert.Equal(3, changes);
        Assert.Equal(3, _saves);
    }

    [Fact]
    public async Task Picking_a_script_is_remembered_and_survives_a_rescan() {
        await _library.ScanAsync(full: true);
        PlayerItem four = Item("Four");
        Assert.Equal(2, four.Versions.Count);

        _library.PickScript(four, four.Versions[1]);
        Assert.Equal(four.Versions[1].Key, Item("Four").ScriptKey);

        await _library.ScanAsync(full: true);
        Assert.Equal(four.Versions[1].Key, Item("Four").ScriptKey);
    }

    [Fact]
    public async Task Alternates_can_be_linked_and_unlinked() {
        await _library.ScanAsync(full: true);
        string script = _workspace.WriteScript("Other name.funscript", ScriptBuilder.Basic((0, 0), (500, 100)));

        Assert.Equal(1, await _library.AddAlternatesAsync(Item("Four"), [script]));
        Assert.Equal(0, await _library.AddAlternatesAsync(Item("Four"), [script]));
        Assert.Equal(3, Item("Four").Versions.Count);

        _library.RemoveAlternate(Item("Four"), Item("Four").Versions[2]);
        Assert.Equal(2, Item("Four").Versions.Count);
        Assert.Empty(_settings.Player.Alternates);
    }

    [Fact]
    public async Task Recently_added_goes_by_when_the_file_arrived_newest_first() {
        File.SetCreationTime(_workspace.Path("Four.mp4"), DateTime.Now.AddDays(-2));
        File.SetCreationTime(_workspace.Path("[Bob] Three.mp4"), DateTime.Now.AddDays(-90));
        File.SetCreationTime(_workspace.Path("[Ada] One.mp4"), DateTime.Now.AddDays(-1));
        File.SetCreationTime(_workspace.Path("(ada) Two.mp4"), DateTime.Now.AddDays(-60));
        File.SetCreationTime(_workspace.Path("[1080p] Five.mp4"), DateTime.Now.AddDays(-60));

        var read = new TaskCompletionSource();
        _library.DetailsChanged += () => {
            if (_library.Items.All(item => _library.DetailsOf(item) is not null)) read.TrySetResult();
        };
        await _library.ScanAsync(full: true);
        await read.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(["[Ada] One", "Four"], Names(_library.Query(LibraryCategory.RecentlyAdded, new PlayerFilter { Sort = PlayerSort.Name, Descending = true })));
        Assert.Equal(4, _library.Query(LibraryCategory.All, new PlayerFilter { AddedWithinDays = 61 }).Count);
    }
}

public sealed class VideoAuthorsTests
{
    [Theory]
    [InlineData("[Studio] Scene", null, "Studio")]
    [InlineData("(Ada, Bob) Scene", "bob", "Ada|Bob")]
    [InlineData("Scene", "Cy", "Cy")]
    [InlineData("[4K60] Scene", null, "")]
    [InlineData("[HMV] Scene", "Cy", "Cy")]
    [InlineData("[260517] Scene", "https://example.com/me", "")]
    [InlineData("Scene [Ada]", null, "")]
    [InlineData("[5kyyy] Scene", null, "5kyyy")]
    public void Finds_who_a_video_is_by(string name, string? creator, string expected) =>
        Assert.Equal(expected, string.Join('|', VideoAuthors.Of(name, creator)));
}

public sealed class PlayQueueTests
{
    private static bool Always(string path) => true;

    [Fact]
    public void Goes_down_the_queue_and_stops_at_the_end() {
        var queue = new PlayQueue();
        queue.Fill("All Videos", ["a", "b", "c"]);
        queue.Started("b");

        Assert.Equal("c", queue.Next(1, shuffle: false, repeat: true, Always));
        Assert.Equal("a", queue.Next(-1, shuffle: false, repeat: true, Always));

        queue.Started("c");
        Assert.Null(queue.Next(1, shuffle: false, repeat: true, Always));
    }

    [Fact]
    public void A_playlist_repeats_when_asked_and_passes_over_what_is_gone() {
        var queue = new PlayQueue();
        queue.Fill("Mix", ["a", "b"], new Playlist { Name = "Mix", Videos = ["a", "b"] });
        queue.Started("b");

        Assert.Null(queue.Next(1, shuffle: false, repeat: false, Always));
        Assert.Equal("a", queue.Next(1, shuffle: false, repeat: true, Always));
        Assert.Equal("b", queue.Next(1, shuffle: false, repeat: true, path => path != "a"));
    }

    [Fact]
    public void Follows_a_whole_playlist_but_not_part_of_one() {
        var playlist = new Playlist { Name = "Mix", Videos = ["a", "b", "c"] };
        var settings = new PlayerSettings { Playlists = [playlist] };
        var whole = new PlayQueue();
        var part = new PlayQueue();
        whole.Fill("Mix", ["a", "b", "c"], playlist);
        part.Fill("Mix", ["a", "c"], playlist);

        playlist.Swap("a", "c");

        Assert.True(whole.Follow(settings));
        Assert.False(whole.Follow(settings));
        Assert.Equal(["c", "b", "a"], whole.Videos);
        Assert.False(part.Follow(settings));
        Assert.Equal(["a", "c"], part.Videos);
    }

    [Fact]
    public void Shuffling_plays_each_once_and_goes_back_the_way_it_came() {
        var queue = new PlayQueue(new Random(3));
        queue.Fill("Mix", ["a", "b", "c"], new Playlist { Name = "Mix", Videos = ["a", "b", "c"] });
        var played = new List<string>();

        while (queue.Next(1, shuffle: true, repeat: false, Always) is { } next) {
            queue.Started(next);
            played.Add(next);
        }

        Assert.Equal(["a", "b", "c"], played.Order());
        Assert.Equal(played[1], queue.Next(-1, shuffle: true, repeat: false, Always));
    }
}

public sealed class ThumbnailStoreTests : IDisposable
{
    private readonly TempWorkspace _workspace = new();
    private readonly FakeProcessRunner _runner = new();

    public void Dispose() => _workspace.Dispose();

    private ThumbnailStore NewStore() => new(_workspace.Path("thumbs"), _runner, () => "ffmpeg");

    [Fact]
    public async Task Takes_a_picture_a_fifth_in_once_and_keeps_it() {
        string video = _workspace.WriteVideo("A.mp4");
        _runner.Respond = call => {
            File.WriteAllText(call.Arguments[^1], "picture");
            return string.Empty;
        };

        string? first = await NewStore().EnsureAsync(video, new FileStamp(1, 2), 100_000);
        string? again = await NewStore().EnsureAsync(video, new FileStamp(1, 2), 100_000);

        Assert.Equal("picture", File.ReadAllText(first!));
        Assert.Equal(first, again);
        var call = Assert.Single(_runner.Invocations);
        Assert.Equal("20", call.Arguments[call.Arguments.ToList().IndexOf("-ss") + 1]);
        Assert.Single(Directory.GetFiles(_workspace.Path("thumbs")));
    }

    [Fact]
    public async Task Making_them_again_replaces_pictures_and_retries_failures_but_keeps_what_cannot_be_replaced() {
        string[] videos = [.. new[] { "A.mp4", "B.mp4", "C.mp4" }.Select(name => _workspace.WriteVideo(name))];
        ThumbnailStore store = NewStore();
        string round = "old", broken = "B.mp4";
        _runner.Respond = call => {
            if (!call.Arguments.Any(argument => argument.EndsWith(broken, StringComparison.Ordinal))) File.WriteAllText(call.Arguments[^1], round);
            return string.Empty;
        };
        foreach (string video in videos) await store.EnsureAsync(video, null, 100_000);

        (round, broken) = ("new", "C.mp4");
        using var remaker = new ThumbnailRemaker(store, () => [.. videos.Select(video => (video, (FileStamp?)null, (int?)100_000))], () => false);
        string? said = null;
        remaker.Finished += text => said = text;
        await remaker.StartAsync();

        Assert.Equal(["new", "new", "old"], videos.Select(video => File.ReadAllText(store.PathOf(video, null))));
        Assert.Equal("Made 2 thumbnails. 1 could not be made.", said);
        Assert.False(remaker.Running);
        Assert.Equal(3, Directory.GetFiles(_workspace.Path("thumbs")).Length);
    }

    [Fact]
    public async Task Making_previews_again_does_the_missing_ones_first_and_leaves_pictures_alone() {
        string[] videos = [.. new[] { "A.mp4", "B.mp4" }.Select(name => _workspace.WriteVideo(name))];
        ThumbnailStore store = NewStore();
        string round = "old";
        _runner.Respond = call => {
            File.WriteAllText(call.Arguments[^1], round);
            return string.Empty;
        };
        await store.EnsureAsync(videos[0], null, 100_000);
        await store.EnsurePreviewAsync(videos[0], null, 100_000);

        round = "new";
        using var remaker = new ThumbnailRemaker(store, () => [.. videos.Select(video => (video, (FileStamp?)null, (int?)100_000))], () => false, previews: true);
        await remaker.StartAsync();

        Assert.Equal(["new", "new"], videos.Select(video => File.ReadAllText(store.PreviewPathOf(video, null))));
        Assert.Equal("old", File.ReadAllText(store.PathOf(videos[0], null)));
        Assert.Contains(videos[1], _runner.Invocations[2].Arguments);
        Assert.Contains(videos[0], _runner.Invocations[3].Arguments);
        Assert.Equal("Made 2 previews.", remaker.Status);
    }

    [Fact]
    public async Task Making_them_again_waits_while_held_and_can_be_stopped() {
        string video = _workspace.WriteVideo("A.mp4");
        using var remaker = new ThumbnailRemaker(NewStore(), () => [(video, null, 100_000)], () => true);

        Task run = remaker.StartAsync();
        Assert.True(remaker.Running);
        remaker.Stop();
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(remaker.Running);
        Assert.Equal("Stopped after 0 of 1.", remaker.Status);
        Assert.Empty(_runner.Invocations);
    }

    [Fact]
    public void A_changed_video_gets_another_picture() {
        ThumbnailStore store = NewStore();
        Assert.NotEqual(store.PathOf("a", new FileStamp(1, 2)), store.PathOf("a", new FileStamp(1, 3)));
        Assert.Equal(store.PathOf("a", null), store.PathOf("A", null));
    }

    [Fact]
    public async Task A_video_with_no_picture_is_tried_from_the_start_then_left_alone() {
        string video = _workspace.WriteVideo("A.mp4");
        ThumbnailStore store = NewStore();

        Assert.Null(await store.EnsureAsync(video, null, 100_000));
        Assert.Null(await store.EnsureAsync(video, null, 100_000));
        Assert.Equal(2, _runner.Invocations.Count);
    }

    [Fact]
    public async Task A_video_shorter_than_it_says_gets_a_picture_of_its_start() {
        string video = _workspace.WriteVideo("A.mp4");
        _runner.Respond = call => {
            if (SecondsOf(call) == "20") throw new ExternalToolException("ffmpeg", -22, "nothing was written");
            File.WriteAllText(call.Arguments[^1], "start");
            return string.Empty;
        };

        Assert.Equal("start", File.ReadAllText((await NewStore().EnsureAsync(video, null, 100_000))!));
    }

    [Theory]
    [InlineData("Black", "Red", "20,50", "Red")]
    [InlineData("White", "Red", "20,50", "Red")]
    [InlineData("Red", "Blue", "20", "Red")]
    [InlineData("Black", "White", "20,50", "Black")]
    public async Task A_black_or_white_picture_is_taken_halfway_instead(string first, string second, string taken, string kept) {
        string video = _workspace.WriteVideo("A.mp4");
        _runner.Respond = call => {
            Paint(call.Arguments[^1], Color.FromName(SecondsOf(call) == "20" ? first : second));
            return string.Empty;
        };

        string? path = await NewStore().EnsureAsync(video, null, 100_000);

        using var picture = new Bitmap(path!);
        Color expected = Color.FromName(kept), actual = picture.GetPixel(100, 100);
        Assert.True(Math.Abs(expected.R - actual.R) + Math.Abs(expected.G - actual.G) + Math.Abs(expected.B - actual.B) < 20, actual.ToString());
        Assert.Equal(taken, string.Join(',', _runner.Invocations.Select(SecondsOf)));
        Assert.Single(Directory.GetFiles(_workspace.Path("thumbs")));
    }

    [Fact]
    public void A_mostly_black_picture_that_shows_something_is_not_blank() {
        using var picture = new Bitmap(320, 180);
        using (Graphics g = Graphics.FromImage(picture)) {
            g.Clear(Color.Black);
            Assert.True(BlankPicture.IsBlank(picture));
            g.FillRectangle(Brushes.Gray, 120, 60, 60, 60);
        }

        Assert.False(BlankPicture.IsBlank(picture));
    }

    [Fact]
    public async Task A_preview_is_made_once_from_moments_along_the_video() {
        string video = _workspace.WriteVideo("A.mp4");
        _runner.Respond = call => {
            File.WriteAllText(call.Arguments[^1], "gif");
            return string.Empty;
        };

        string? path = await NewStore().EnsurePreviewAsync(video, null, 100_000);

        Assert.Equal(path, await NewStore().EnsurePreviewAsync(video, null, 100_000));
        Assert.EndsWith(".gif", path);
        IReadOnlyList<string> arguments = Assert.Single(_runner.Invocations).Arguments;
        Assert.Equal(["10", "28", "46", "64", "82"], arguments.Zip(arguments.Skip(1)).Where(pair => pair.First == "-ss").Select(pair => pair.Second));

        await NewStore().EnsurePreviewAsync(_workspace.WriteVideo("Short.mp4"), null, 5000);
        Assert.Single(_runner.Invocations[1].Arguments, argument => argument == "-i");
    }

    private static string SecondsOf(FakeProcessRunner.Invocation call) => call.Arguments[call.Arguments.ToList().IndexOf("-ss") + 1];

    private static void Paint(string path, Color colour) {
        using var picture = new Bitmap(320, 180);
        using (Graphics g = Graphics.FromImage(picture)) g.Clear(colour);
        picture.Save(path, System.Drawing.Imaging.ImageFormat.Jpeg);
    }
}
