using System.Text.Json;
using System.Windows.Forms;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.UI;

namespace AttcksMergeTool.Tests;

public class ShuffleOrderTests
{
    private static readonly string[] Videos = [.. Enumerable.Range(0, 20).Select(i => $"v{i}")];

    private static string? PlayNext(ShuffleOrder order, string[] shown, bool repeat = false, Func<string, bool>? playable = null) {
        string? next = order.Next(shown, repeat, playable ?? (_ => true));
        if (next is not null) order.Record(next);
        return next;
    }

    [Fact]
    public void Every_video_plays_once_in_a_random_order_and_then_it_ends() {
        var order = new ShuffleOrder(new Random(1));
        order.Reset("v5");

        List<string> played = ["v5"];
        while (PlayNext(order, Videos) is { } next) played.Add(next);

        Assert.Equal(Videos.Order(), played.Order());
        Assert.NotEqual(Videos, played);
        Assert.NotNull(PlayNext(order, Videos));  // Asked again, it starts another round.
    }

    [Fact]
    public void Repeat_starts_another_round_without_playing_one_twice_running() {
        var order = new ShuffleOrder(new Random(1));
        string? last = null;

        for (int i = 0; i < 200; i++) {
            string? next = PlayNext(order, ["a", "b", "c"], repeat: true);
            Assert.NotNull(next);
            Assert.NotEqual(last, next);
            last = next;
        }

        order.Reset("only");
        Assert.Equal("only", PlayNext(order, ["only"], repeat: true));
    }

    [Fact]
    public void Previous_goes_back_through_what_played_and_next_forward_again() {
        var order = new ShuffleOrder(new Random(1));
        string first = PlayNext(order, Videos)!, second = PlayNext(order, Videos)!, third = PlayNext(order, Videos)!;

        Assert.Equal(second, order.Previous(Videos, _ => true));
        order.Record(second);
        Assert.Equal(first, order.Previous(Videos, _ => true));
        order.Record(first);
        Assert.Null(order.Previous(Videos, _ => true));

        Assert.Equal(second, PlayNext(order, Videos));
        Assert.Equal(third, PlayNext(order, Videos));
        Assert.DoesNotContain(PlayNext(order, Videos), new[] { first, second, third });
    }

    [Fact]
    public void Only_videos_shown_and_present_are_picked() {
        var order = new ShuffleOrder(new Random(1));
        order.Reset("hidden");

        Assert.Equal("b", PlayNext(order, ["a", "b", "c"], playable: path => path == "b"));
        Assert.Null(order.Previous(["a", "b", "c"], _ => true));
        Assert.Null(order.Next([], repeat: true, _ => true));
        Assert.Null(order.Next(["a", "b"], repeat: true, _ => false));
    }

    [Fact]
    public void Shuffle_is_remembered_and_has_a_key() {
        Assert.True(JsonSerializer.Deserialize<PlayerSettings>(JsonSerializer.Serialize(new PlayerSettings { Shuffle = true }))!.Shuffle);
        Assert.Equal(PlayerCommand.ToggleShuffle, PlayerHotkeys.Find(Keys.R, typing: false, inList: true));
    }
}
