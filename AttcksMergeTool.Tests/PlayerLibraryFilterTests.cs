using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;
using System.Windows.Forms;

using AttcksMergeTool.UI;

namespace AttcksMergeTool.Tests;

public class PlayerFilterTests
{
    private static PlayerItem Item(string name, int siblings = -1) =>
        new($@"C:\v\{name}.mp4", siblings < 0 ? null : new SceneScripts(name, $@"C:\v\{name}.funscript", [.. new[] { "roll", "pitch", "twist", "surge", "sway" }.Take(siblings).Select(axis => $@"C:\v\{name}.{axis}.funscript")]));

    private static VideoDetails Minutes(double minutes, int axes) => new((int)(minutes * 60_000), axes, DateTime.MinValue);

    [Fact]
    public void AddedTodayStartsAtMidnight() {
        var filter = new PlayerFilter { AddedWithinDays = 0 };
        VideoDetails Added(DateTime when) => new(null, 0, when, when);

        Assert.True(filter.IsActive);
        Assert.True(filter.Matches(Item("A"), Added(DateTime.Today), false, false));
        Assert.False(filter.Matches(Item("A"), Added(DateTime.Today.AddSeconds(-1)), false, false));
        Assert.False(filter.Matches(Item("A"), null, false, false));
    }

    [Fact]
    public void Every_word_of_the_text_must_appear_in_the_name() {
        var filter = new PlayerFilter { Text = "blue scene" };

        Assert.True(filter.Matches(Item("Scene Blue 2"), null, false, false));
        Assert.False(filter.Matches(Item("Scene Red"), null, false, false));
    }

    [Theory]
    [InlineData(ScriptFilter.MultiAxis, 3, true)]
    [InlineData(ScriptFilter.MultiAxis, 1, false)]
    [InlineData(ScriptFilter.SingleAxis, 1, true)]
    [InlineData(ScriptFilter.NoScript, 0, true)]
    [InlineData(ScriptFilter.AnyScript, 0, false)]
    public void Script_filters_go_by_the_axes_read(ScriptFilter script, int axes, bool shown) =>
        Assert.Equal(shown, new PlayerFilter { Script = script }.Matches(Item("A", 0), Minutes(1, axes), false, false));

    /// <remarks>Before the scripts are read, a per-axis file is enough to call it multi-axis.</remarks>
    [Fact]
    public void Until_read_per_axis_files_mark_a_video_multi_axis() =>
        Assert.True(new PlayerFilter { Script = ScriptFilter.MultiAxis }.Matches(Item("A", 2), null, false, false));

    [Fact]
    public void Length_limits_are_inclusive_and_hide_unmeasured_videos() {
        var filter = new PlayerFilter { MinMinutes = 5, MaxMinutes = 10 };

        Assert.True(filter.Matches(Item("A"), Minutes(5, 0), false, false));
        Assert.True(filter.Matches(Item("A"), Minutes(10, 0), false, false));
        Assert.False(filter.Matches(Item("A"), Minutes(11, 0), false, false));
        Assert.False(filter.Matches(Item("A"), null, false, false));
    }

    [Theory]
    [InlineData(FlagFilter.Favorites, true, false, true)]
    [InlineData(FlagFilter.Favorites, false, true, false)]
    [InlineData(FlagFilter.FlaggedForDelete, false, true, true)]
    [InlineData(FlagFilter.NotFlaggedForDelete, true, true, false)]
    [InlineData(FlagFilter.Unflagged, false, false, true)]
    [InlineData(FlagFilter.Unflagged, true, false, false)]
    public void Flag_filters(FlagFilter flags, bool favorite, bool delete, bool shown) =>
        Assert.Equal(shown, new PlayerFilter { Flags = flags }.Matches(Item("A"), null, favorite, delete));

    [Fact]
    public void Sorting_by_length_puts_unmeasured_videos_last_either_way() {
        PlayerItem a = Item("A"), b = Item("B"), c = Item("C");
        var details = new Dictionary<PlayerItem, VideoDetails> { [a] = Minutes(3, 1), [c] = Minutes(9, 1) };

        List<string> Sorted(bool descending) => [.. new PlayerFilter { Sort = PlayerSort.Length, Descending = descending }
            .Apply([a, b, c], item => details.GetValueOrDefault(item), _ => false, _ => false).Select(item => item.Name)];

        Assert.Equal(["A", "C", "B"], Sorted(false));
        Assert.Equal(["C", "A", "B"], Sorted(true));
    }
}

public class PlayerDetailsCacheTests
{
    [Fact]
    public void Cached_details_go_stale_when_the_video_changes() {
        using var workspace = new TempWorkspace();
        string video = workspace.WriteVideo("A.mp4");
        var item = new PlayerItem(video, null);
        PlayerDetailsCache cache = PlayerDetailsCache.InMemory();

        string stamp = PlayerDetailsCache.StampOf(item);
        cache.Set(item, stamp, new VideoDetails(1000, 0, DateTime.MinValue));
        Assert.NotNull(cache.Get(item, stamp));

        File.AppendAllText(video, "more");
        Assert.Null(cache.Get(item, PlayerDetailsCache.StampOf(item)));
    }

    [Fact]
    public void The_cache_survives_a_save_and_load() {
        using var workspace = new TempWorkspace();
        var item = new PlayerItem(workspace.WriteVideo("A.mp4"), null);
        string path = workspace.Path("cache.json");
        string stamp = PlayerDetailsCache.StampOf(item);

        PlayerDetailsCache cache = PlayerDetailsCache.Load(path);
        cache.Set(item, stamp, new VideoDetails(123_000, 6, DateTime.MinValue));
        cache.Save([item]);

        Assert.Equal(123_000, PlayerDetailsCache.Load(path).Get(item, stamp)?.DurationMs);
    }
}

public class PlayerHotkeyTests
{
    [Fact]
    public void No_key_is_bound_twice() {
        List<Keys> keys = [.. PlayerHotkeys.Bindings.SelectMany(binding => binding.Keys)];
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void The_list_keeps_its_navigation_keys_and_fields_keep_their_letters() {
        Assert.Null(PlayerHotkeys.Find(Keys.Down, typing: false, inList: true));
        Assert.Equal(PlayerCommand.VolumeDown, PlayerHotkeys.Find(Keys.Down, typing: false, inList: false));
        Assert.Equal(PlayerCommand.ToggleDeleteFlag, PlayerHotkeys.Find(Keys.Delete, typing: false, inList: true));
        Assert.Null(PlayerHotkeys.Find(Keys.L, typing: true, inList: false));
        Assert.Equal(PlayerCommand.ShowKeys, PlayerHotkeys.Find(Keys.F1, typing: true, inList: false));
    }
}
