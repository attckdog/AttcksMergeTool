using System.Text.Json;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class SceneMarksTests
{
    private static readonly SceneMark[] Three = [new("A", 0, 10_000), new("B", 10_000, 20_000), new("C", 30_000, 40_000)];

    [Fact]
    public void OpenFunscripter_chapters_and_bookmarks_are_read_from_the_metadata() {
        IReadOnlyList<SceneMark> marks = SceneMarks.Of(Parse("""
            {"actions":[],"metadata":{
              "chapters":[{"name":"Intro","startTime":"00:00:00.000","endTime":"00:00:38.777"},{"name":"","startTime":"01:02:03.500","endTime":"00:00:00.000"}],
              "bookmarks":[{"name":" Drop ","time":"00:01:00.250"}]}}
            """));

        Assert.Equal([new("Intro", 0, 38_777), new("", 3_723_500), new("Drop", 60_250, IsBookmark: true)], marks);
    }

    [Fact]
    public void Merge_markers_are_read_from_the_root() {
        Assert.Equal([new("One", 0, IsBookmark: true), new("Two", 5000, IsBookmark: true)],
            SceneMarks.Of(Parse("""{"bookmarks":[{"name":"One","time":0},{"name":"Two","time":5000}]}""")));
    }

    [Theory]
    [InlineData("""{"actions":[{"at":1,"pos":2}],"metadata":{"chapters":"none","bookmarks":{"a":1}}}""")]
    [InlineData("""{"actions":[{"at":1,"pos":2}],"metadata":{"chapters":[null,3,{"name":5},{"startTime":"soon"},{"startTime":"-1"}],"bookmarks":null}}""")]
    [InlineData("""{"actions":[{"at":1,"pos":2}],"bookmarks":[null,{"name":null,"time":"later"},{"name":"x","time":null},{"name":"y","time":{"a":[1]}}]}""")]
    public void Odd_entries_are_left_out_and_the_script_still_loads(string json) {
        Funscript script = Parse(json);

        Assert.Single(script.Actions!);
        Assert.Empty(SceneMarks.Of(script));
    }

    [Fact]
    public void A_bookmark_time_may_be_text_or_a_fraction_and_is_written_as_a_number() {
        Funscript script = Parse("""{"bookmarks":[{"name":"a","time":"00:00:02.500"},{"name":"b","time":1500.4}]}""");

        Assert.Equal([2500, 1500], script.Bookmarks!.Select(bookmark => bookmark.Time));
        Assert.Contains("\"time\":2500", JsonSerializer.Serialize(script));
    }

    [Fact]
    public async Task Video_chapters_come_from_ffprobe() {
        var probe = new FFprobe(new FakeProcessRunner {
            Respond = _ => """{"chapters":[{"id":0,"time_base":"1/1000","start":0,"start_time":"0.000000","end":5505,"end_time":"5.505000","tags":{"title":"Start"}},{"start_time":"5.505000","end_time":"9.0"}]}"""
        });

        Assert.Equal([new SceneMark("Start", 0, 5505), new SceneMark("", 5505, 9000)], await probe.GetChaptersAsync("v.mp4"));
        Assert.Empty(await new FFprobe(new FakeProcessRunner { Respond = _ => "" }).GetChaptersAsync("v.mp4"));
        Assert.Empty(await new FFprobe(new FakeProcessRunner { Respond = _ => throw new ExternalToolException("ffprobe", 1, "no") }).GetChaptersAsync("v.mp4"));
    }

    [Fact]
    public void A_place_both_mark_is_listed_once_as_a_chapter_with_the_better_name() {
        IReadOnlyList<SceneMark> marks = SceneMarks.Combine(
            [new("Chapter 01", 0, 5000), new("Chapter 02", 5000, 9000)],
            [new("Intro", 40, IsBookmark: true), new("Drop", 5900, IsBookmark: true), new("", 7000, IsBookmark: true)]);

        Assert.Equal([new("Intro", 0, 5000), new("Drop", 5000, 9000), new("Bookmark 1", 7000, IsBookmark: true)], marks);
    }

    [Fact]
    public void Unnamed_marks_are_numbered_and_ones_past_the_end_left_out() {
        Assert.Equal(["Chapter 1", "Chapter 2"], SceneMarks.Combine([], [new("", 0, 10), new("", 5000, 6000), new("Late", 9000)], 9000).Select(mark => mark.Name));
    }

    [Fact]
    public void One_chapter_over_the_whole_video_is_none() {
        Assert.Empty(SceneMarks.Combine([new("Title", 0, 781_887)], []));
        Assert.Single(SceneMarks.Combine([], [new("Drop", 60_000, IsBookmark: true)]));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(9_900, 1)] // A seek to B that landed just short.
    [InlineData(15_000, 1)]
    [InlineData(25_000, -1)] // Between chapters.
    [InlineData(35_000, 2)]
    public void The_current_chapter_is_the_one_the_time_is_in(long ms, int expected) => Assert.Equal(expected, SceneMarks.At(Three, ms));

    [Fact]
    public void A_bookmark_is_current_only_outside_chapters() {
        SceneMark[] marks = [new("Mark", 0, IsBookmark: true), new("A", 5000, 10_000), new("In A", 7000, IsBookmark: true)];

        Assert.Equal(0, SceneMarks.At(marks, 2000));
        Assert.Equal(1, SceneMarks.At(marks, 8000));
        Assert.Equal(2, SceneMarks.At(marks, 12_000));
    }

    [Fact]
    public void Stepping_moves_on_from_where_a_seek_landed() {
        Assert.Equal("C", SceneMarks.Next(Three, 9_900)?.Name);
        Assert.Null(SceneMarks.Next(Three, 30_000));

        Assert.Equal("B", SceneMarks.Previous(Three, 15_000)?.Name);
        Assert.Equal("A", SceneMarks.Previous(Three, 11_000)?.Name);
        Assert.Null(SceneMarks.Previous(Three, 1000));
    }

    private static Funscript Parse(string json) {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".funscript");
        File.WriteAllText(path, json);
        try {
            return ScriptReader.ReadAsync(path).Result;
        } finally {
            File.Delete(path);
        }
    }
}
