using System.Text.Json;
using System.Windows.Forms;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.UI;

namespace AttcksMergeTool.Tests;

public class PlaylistTests
{
    private static PlayerItem Item(string name) => new($@"C:\v\{name}.mp4", null);

    private static string PathOf(string name) => $@"C:\v\{name}.mp4";

    [Fact]
    public void Adding_skips_videos_already_in_it_case_ignored() {
        var playlist = new Playlist { Name = "P" };

        Assert.Equal(2, playlist.Add([PathOf("A"), PathOf("B")]));
        Assert.Equal(1, playlist.Add([PathOf("a").ToUpperInvariant(), PathOf("C")]));
        Assert.Equal([PathOf("A"), PathOf("B"), PathOf("C")], playlist.Videos);
    }

    [Fact]
    public void Items_come_back_in_playlist_order_and_videos_not_in_the_library_are_left_out() {
        var playlist = new Playlist { Videos = [PathOf("C"), PathOf("Gone"), PathOf("A")] };

        List<PlayerItem> items = playlist.ItemsOf([Item("A"), Item("B"), Item("C")]);

        Assert.Equal(["C", "A"], items.Select(item => item.Name));
        Assert.Equal(3, playlist.Videos.Count);
    }

    [Fact]
    public void Swap_exchanges_two_videos_and_ignores_unknown_ones() {
        var playlist = new Playlist { Videos = [PathOf("A"), PathOf("B"), PathOf("C")] };

        Assert.True(playlist.Swap(PathOf("A"), PathOf("C")));
        Assert.Equal([PathOf("C"), PathOf("B"), PathOf("A")], playlist.Videos);
        Assert.False(playlist.Swap(PathOf("A"), PathOf("Nope")));
    }

    [Fact]
    public void Remove_takes_out_every_path_given() {
        var playlist = new Playlist { Videos = [PathOf("A"), PathOf("B"), PathOf("C")] };

        Assert.Equal(2, playlist.Remove([PathOf("a"), PathOf("C"), PathOf("Nope")]));
        Assert.Equal([PathOf("B")], playlist.Videos);
    }

    [Fact]
    public void Shuffle_keeps_every_video() {
        var playlist = new Playlist { Videos = [.. Enumerable.Range(0, 20).Select(i => PathOf(i.ToString()))] };
        List<string> before = [.. playlist.Videos];

        playlist.Shuffle(new Random(1));

        Assert.Equal(before.Order(), playlist.Videos.Order());
    }

    [Fact]
    public void Blank_names_are_dropped_and_same_named_playlists_merged() {
        List<Playlist> cleaned = Playlist.CleanAll([
            new Playlist { Name = " Mix ", Videos = [PathOf("A"), PathOf("A"), " "] },
            new Playlist { Name = "  " , Videos = [PathOf("B")] },
            null,
            new Playlist { Name = "mix", Videos = [PathOf("C"), PathOf("A")] }
        ]);

        Playlist mix = Assert.Single(cleaned);
        Assert.Equal("Mix", mix.Name);
        Assert.Equal([PathOf("A"), PathOf("C")], mix.Videos);
    }

    [Fact]
    public void An_active_playlist_that_no_longer_exists_falls_back_to_the_library() {
        var settings = new PlayerSettings { Playlists = [new Playlist { Name = "Mix" }], ActivePlaylist = "Gone" };
        settings.Normalize();
        Assert.Equal(string.Empty, settings.ActivePlaylist);

        settings.ActivePlaylist = "mix";
        settings.Normalize();
        Assert.Equal("Mix", settings.ActivePlaylist);
    }

    [Fact]
    public void Clone_copies_the_playlists_rather_than_sharing_them() {
        var settings = new PlayerSettings { Playlists = [new Playlist { Name = "Mix", Videos = [PathOf("A")] }] };

        PlayerSettings copy = settings.Clone();
        copy.Playlists[0].Videos.Add(PathOf("B"));

        Assert.Single(settings.Playlists[0].Videos);
    }

    [Fact]
    public void Playlists_survive_a_round_trip_through_json() {
        var settings = new PlayerSettings {
            Playlists = [new Playlist { Name = "Mix", Videos = [PathOf("B"), PathOf("A")] }],
            ActivePlaylist = "Mix",
            RepeatPlaylist = true
        };

        PlayerSettings read = JsonSerializer.Deserialize<PlayerSettings>(JsonSerializer.Serialize(settings))!;

        Assert.Equal([PathOf("B"), PathOf("A")], Assert.Single(read.Playlists).Videos);
        Assert.Equal("Mix", read.ActivePlaylist);
        Assert.True(read.RepeatPlaylist);
    }

    [Fact]
    public void Alt_arrows_reorder_even_while_the_list_has_focus() {
        Assert.Equal(PlayerCommand.MoveUpInPlaylist, PlayerHotkeys.Find(Keys.Alt | Keys.Up, typing: false, inList: true));
        Assert.Equal(PlayerCommand.MoveDownInPlaylist, PlayerHotkeys.Find(Keys.Alt | Keys.Down, typing: false, inList: true));
        Assert.Contains("Alt+Up", PlayerHotkeys.Help());
    }
}
