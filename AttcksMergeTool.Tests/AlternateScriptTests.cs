using System.Text.Json;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

/// <summary>Several scripts for one video: found by name, or linked by hand.</summary>
public class AlternateScriptTests
{
    private static PlayerSettings Player(TempWorkspace workspace) => new() {
        VideoFolders = [workspace.Path("Videos")],
        ScriptFolders = [workspace.Path("Scripts")]
    };

    private static ScriptNameFixSettings Finder(TempWorkspace workspace) => new() {
        VideoFolders = [workspace.Path("Videos")],
        ScriptFolders = [workspace.Path("Scripts")]
    };

    /// <summary>A script whose size depends on <paramref name="moves"/>, so different numbers are different scripts.</summary>
    private static string Script(TempWorkspace workspace, string path, int moves) =>
        Path.GetFullPath(workspace.WriteScript(path, ScriptBuilder.Basic([.. Enumerable.Range(0, moves).Select(i => (i * 500, i % 2 * 100))])));

    private static PlayerItem Only(PlayerSettings settings) => Assert.Single(PlayerLibrary.Scan(settings).Items);

    private static string[] Names(PlayerItem item) => [.. item.Versions.Select(version => version.Scene.Name)];

    [Fact]
    public void Versions_named_for_the_video_each_have_their_own_axes() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene.mp4");
        Script(workspace, "Videos/Scene.funscript", 2);
        Script(workspace, "Videos/Scene.twist.funscript", 2);
        Script(workspace, "Videos/Scene.Bob.funscript", 3);
        Script(workspace, "Videos/Scene.Bob.roll.funscript", 3);

        PlayerItem item = Only(Player(workspace));

        Assert.Equal(["Scene", "Scene.Bob"], Names(item));
        Assert.Equal(["Default", "Bob"], item.Versions.Select(version => item.LabelOf(version)));
        Assert.Equal("Bob, by Bobby", item.LabelOf(item.Versions[1], "Bobby"));
        Assert.EndsWith("Scene.twist.funscript", Assert.Single(item.Scene!.SiblingScriptPaths));
        Assert.EndsWith("Scene.Bob.roll.funscript", Assert.Single(item.Versions[1].Scene.SiblingScriptPaths));
    }

    [Fact]
    public async Task A_version_plays_its_own_axes() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene.mp4");
        Script(workspace, "Videos/Scene.funscript", 2);
        Script(workspace, "Videos/Scene.Bob.funscript", 3);
        Script(workspace, "Videos/Scene.Bob.roll.funscript", 3);

        ScriptOverview overview = await ScriptAnalysis.LoadAsync(Only(Player(workspace)).Versions[1].Scene);

        Assert.Equal(["L0", "R1"], overview.Tracks.Select(track => track.Axis));
        Assert.Equal(3, overview.Tracks[0].Actions.Count);
    }

    [Fact]
    public void The_same_name_in_another_folder_is_a_version_unless_it_is_a_copy() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene.mp4");
        Script(workspace, "Videos/Scene.funscript", 2);
        Script(workspace, "Scripts/Backup/Scene.funscript", 2);
        Script(workspace, "Scripts/Bob/Scene.funscript", 3);
        Script(workspace, "Scripts/Bob/Scene.pitch.funscript", 3);

        PlayerItem item = Only(Player(workspace));

        Assert.Equal(["Default", "In Bob"], item.Versions.Select(version => item.LabelOf(version)));
        Assert.Empty(item.Versions[0].Scene.SiblingScriptPaths);
        Assert.Single(item.Versions[1].Scene.SiblingScriptPaths);
    }

    [Fact]
    public void An_axis_file_kept_apart_from_the_only_script_is_still_used() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene.mp4");
        Script(workspace, "Videos/Scene.funscript", 2);
        Script(workspace, "Scripts/Scene.roll.funscript", 2);

        Assert.Single(Only(Player(workspace)).Scene!.SiblingScriptPaths);
    }

    [Fact]
    public void A_linked_script_is_offered_and_brings_its_axis_files() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene.mp4");
        Script(workspace, "Videos/Scene.funscript", 2);
        string inside = Script(workspace, "Scripts/Bobs take.funscript", 3);
        Script(workspace, "Scripts/Bobs take.roll.funscript", 3);
        string outside = Script(workspace, "Elsewhere/Anns take.funscript", 4);
        Script(workspace, "Elsewhere/Anns take.twist.funscript", 4);

        PlayerSettings settings = Player(workspace);
        Assert.True(settings.AddAlternate("scene", inside));
        Assert.False(settings.AddAlternate("Scene", inside));
        settings.AddAlternate("Scene", outside);
        settings.AddAlternate("Scene", workspace.Path("Scripts/Gone.funscript"));

        PlayerItem item = Only(settings);

        Assert.Equal(["Scene", "Bobs take", "Anns take"], Names(item));
        Assert.Equal([false, true, true], item.Versions.Select(version => version.Linked));
        Assert.All(item.Versions.Skip(1), version => Assert.Single(version.Scene.SiblingScriptPaths));
        Assert.Equal(0, item.VersionIndex);
    }

    [Fact]
    public void The_script_picked_is_used_until_it_is_gone() {
        using var workspace = new TempWorkspace();
        string video = Path.GetFullPath(workspace.WriteVideo("Videos/Scene.mp4"));
        Script(workspace, "Videos/Scene.funscript", 2);
        string easy = Script(workspace, "Videos/Scene.easy.funscript", 3);

        PlayerSettings settings = Player(workspace);
        settings.ScriptChoices[video] = easy;
        Assert.Equal(easy, Only(settings).ScriptKey);
        Assert.Equal(1, Only(settings).VersionIndex);

        File.Delete(easy);
        Assert.EndsWith("Scene.funscript", Only(settings).ScriptKey);
    }

    [Fact]
    public void Links_and_picks_survive_saving() {
        var settings = new PlayerSettings();
        settings.AddAlternate("Scene", @"C:\s\Take.funscript");
        settings.ScriptChoices[@"C:\v\Scene.mp4"] = @"C:\s\Take.funscript";

        PlayerSettings loaded = JsonSerializer.Deserialize<PlayerSettings>(JsonSerializer.Serialize(settings))!;
        loaded.Normalize();
        PlayerSettings copy = loaded.Clone();
        loaded.RemoveAlternate("SCENE", @"c:\s\take.funscript");

        Assert.Empty(loaded.Alternates);
        Assert.Single(copy.Alternates);
        Assert.Equal(@"C:\s\Take.funscript", loaded.ScriptChoices[@"c:\V\scene.mp4"]);
    }

    [Fact]
    public void Deleting_a_video_spares_a_script_linked_to_another() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene.mp4");
        workspace.WriteVideo("Videos/Scene copy.mp4");
        Script(workspace, "Videos/Scene.funscript", 2);
        string bobs = Script(workspace, "Videos/Scene copy.funscript", 3);
        string easy = Script(workspace, "Videos/Scene copy.easy.funscript", 4);

        PlayerSettings settings = Player(workspace);
        settings.AddAlternate("Scene", bobs);
        IReadOnlyList<PlayerItem> items = PlayerLibrary.Scan(settings).Items;

        Assert.Equal([easy], PlayerLibrary.ScriptsDeletedWith(items.Single(item => item.Name == "Scene copy"), settings.Alternates));

        // The linked script is not this video's to delete either.
        Assert.EndsWith("Scene.funscript", Assert.Single(PlayerLibrary.ScriptsDeletedWith(items.Single(item => item.Name == "Scene"), settings.Alternates)));
    }

    [Fact]
    public void A_playlist_merges_the_script_picked() {
        using var workspace = new TempWorkspace();
        string video = Path.GetFullPath(workspace.WriteVideo("Videos/Scene.mp4"));
        Script(workspace, "Videos/Scene.funscript", 2);
        string take = Script(workspace, "Scripts/Bobs take.funscript", 3);
        Script(workspace, "Scripts/Bobs take.roll.funscript", 3);

        PlayerSettings settings = Player(workspace);
        settings.AddAlternate("Scene", take);
        settings.ScriptChoices[video] = take;

        var playlist = new Playlist { Name = "P", Videos = [video] };
        SceneScripts scripts = MergeProject.FromPlaylist(playlist, PlayerLibrary.Scan(settings).Items).CurrentScenes().Single().Scripts!;

        Assert.Equal(take, scripts.MainScriptPath);
        Assert.Single(scripts.SiblingScriptPaths);
    }

    [Fact]
    public void The_filter_finds_videos_with_several_scripts() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/One.mp4");
        workspace.WriteVideo("Videos/Two.mp4");
        Script(workspace, "Videos/One.funscript", 2);
        Script(workspace, "Videos/Two.funscript", 2);
        Script(workspace, "Videos/Two.easy.funscript", 3);

        var filter = new PlayerFilter { Script = ScriptFilter.SeveralScripts };

        Assert.Equal(["Two"], filter.Apply(PlayerLibrary.Scan(Player(workspace)).Items, _ => null, _ => false, _ => false).Select(item => item.Name));
    }

    // --- Suggestions ---

    [Fact]
    public void Scripts_close_to_a_scripted_video_are_suggested() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Lucy Cosplay Show.mp4");
        string own = Script(workspace, "Videos/Lucy Cosplay Show.funscript", 2);
        string tagged = Script(workspace, "Scripts/Lucy Cosplay Show 1080p.funscript", 3);
        Script(workspace, "Scripts/Lucy Cosplay Show 1080p.roll.funscript", 3);
        Script(workspace, "Scripts/Copies/Lucy_Cosplay_Show.funscript", 2);
        Script(workspace, "Scripts/Something Else Entirely.funscript", 5);

        NameFixCandidate candidate = Assert.Single(AlternateScriptFinder.Find(Finder(workspace), []).Candidates);

        Assert.True(candidate.IsAlternate);
        Assert.Equal(tagged, candidate.ScriptPath);
        Assert.Equal(2, candidate.Renames.Count);
        Assert.Equal([own], candidate.CurrentScripts);
        Assert.Null(candidate.UsedBy);

        Assert.Empty(AlternateScriptFinder.Find(Finder(workspace), [new ScriptAlternate { Video = "Lucy Cosplay Show", Script = tagged }]).Candidates);
    }

    /// <remarks>How several scripts were used before: the video duplicated for each.</remarks>
    [Fact]
    public void The_script_of_a_duplicated_video_is_suggested_for_the_other() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Lucy Cosplay Show.mp4");
        workspace.WriteVideo("Videos/Lucy Cosplay Show 1080p.mp4");
        Script(workspace, "Videos/Lucy Cosplay Show.funscript", 2);
        Script(workspace, "Videos/Lucy Cosplay Show 1080p.funscript", 3);

        IReadOnlyList<NameFixCandidate> found = AlternateScriptFinder.Find(Finder(workspace), []).Candidates;

        Assert.Equal(2, found.Count);
        Assert.Equal("Lucy Cosplay Show 1080p", found.Single(candidate => candidate.VideoName == "Lucy Cosplay Show").UsedBy);
    }

    [Fact]
    public void A_linked_script_is_not_offered_for_renaming() {
        using var workspace = new TempWorkspace();
        workspace.WriteVideo("Videos/Scene 1080p.mp4");
        string script = Script(workspace, "Scripts/Scene.funscript", 2);

        Assert.Single(ScriptNameFixer.Find(Finder(workspace)).Candidates);
        Assert.Empty(ScriptNameFixer.Find(Finder(workspace), linked: [script]).Candidates);
    }

    /// <summary>The word index only saves time: it must not lose a match that comparing every pair finds.</summary>
    [Fact]
    public void Nothing_is_missed_by_not_comparing_every_pair() {
        using var workspace = new TempWorkspace();
        string[] words = ["Lucy", "Cosplay", "Show", "Night", "Red", "Dance", "Part", "Demo", "Slow", "Angel"];
        var random = new Random(7);
        string Name() => string.Join(' ', Enumerable.Range(0, random.Next(2, 6)).Select(_ => words[random.Next(words.Length)]));

        string[] videos = [.. Enumerable.Range(0, 60).Select(_ => Name()).Distinct(StringComparer.OrdinalIgnoreCase)];
        string[] scripts = [.. Enumerable.Range(0, 60).Select(_ => Name() + " x").Except(videos, StringComparer.OrdinalIgnoreCase).Distinct()];

        for (int i = 0; i < videos.Length; i++) {
            workspace.WriteVideo($"Videos/{videos[i]}.mp4");
            Script(workspace, $"Videos/{videos[i]}.funscript", 2);
        }

        foreach (string script in scripts) Script(workspace, $"Scripts/{script}.funscript", 3);

        HashSet<string> found = [.. AlternateScriptFinder.Find(Finder(workspace), []).Candidates.Where(candidate => candidate.UsedBy is null).Select(candidate => candidate.VideoName)];
        string[] expected = [.. videos.Where(video => scripts.Any(script =>
            ScriptNameFixer.Compare(ScriptNameFixer.Words.Of(video), ScriptNameFixer.Words.Of(script)) is { Score: >= ScriptNameFixer.MinimumScore }))];

        Assert.NotEmpty(expected);
        Assert.Equal(expected.Order(), found.Order());
    }

    // --- Device ---

    [Fact]
    public void Switching_script_while_playing_eases_the_device_across() {
        static ScriptOverview Holding(int position) => new("S", [new AxisTrack("L0", "s", [
            new ActionPoint { At = 0, Pos = position }, new ActionPoint { At = 60_000, Pos = position }])], 60_000);

        var sync = new DeviceSync { Script = Holding(0) };
        for (int now = 0; now <= 2000; now += 10) sync.Step(now, playing: true, 1, now);

        sync.Script = Holding(100);
        string line = sync.Step(2010, playing: true, 1, 2010)!;

        int interval = int.Parse(line.Trim().Split('I')[1]);
        Assert.InRange(interval, DeviceSync.EaseMs - 20, DeviceSync.EaseMs + 20);
    }
}
