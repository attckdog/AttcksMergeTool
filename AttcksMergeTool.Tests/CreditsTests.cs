using System.Drawing;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

/// <summary>
/// The credits slides that close the merged video: who each scene credits, how the scenes are
/// split across slides, and how the slides sit on the timeline.
/// </summary>
public class CreditsTests
{
    [Theory]
    [InlineData(@"OpenNSFW VA\Female\728Kaya [Kaya]\Moans\open mouth.mp3", "@728kaya")]
    [InlineData(@"OpenNSFW VA\Female\Lurkydip\breath.mp3", "@Lurkdip")]
    [InlineData(@"OpenNSFW VA\Male\RayTracingVA\grunt.mp3", "@RayTracingVA_18")]
    [InlineData(@"Sorted\Female\Moaning\1-Low\LHeartVoiceOver [LewdHeart] - soft.mp3", "@lheartvoiceover")]
    [InlineData(@"Sorted\Creature\Alien\Breathing\1-Low\Munt_works - Sectoid.mp3", "@Munt_works")]
    public void A_clip_is_credited_to_the_performer_its_path_names(string relativePath, string performer) {
        Assert.Equal(
            new VoiceClipCredit(performer, VoicePackCredits.PackName),
            VoiceCreditResolver.Resolve(relativePath));
    }

    /// <remarks>
    /// A category folder must never be mistaken for a person, so a clip from a pack nobody
    /// listed credits only the pack it came from.
    /// </remarks>
    [Fact]
    public void A_clip_from_an_unknown_pack_credits_the_pack() {
        Assert.Equal(new VoiceClipCredit(null, "OpenNSFW SFX"), VoiceCreditResolver.Resolve(@"OpenNSFW SFX\Plaps\DrDabblur\plap.wav"));
        Assert.Equal(new VoiceClipCredit(null, VoiceCreditResolver.UnknownSource), VoiceCreditResolver.Resolve("loose.mp3"));
    }

    [Fact]
    public void A_scenes_lines_name_its_script_its_performers_and_each_voice_pack_once() {
        var scene = new SceneCredits("Scene", ["Scripter"], ["Alice", "Bob"]) {
            Voices = [
                new VoiceClipCredit("@728kaya", VoicePackCredits.PackName),
                new VoiceClipCredit("@728kaya", VoicePackCredits.PackName),
                new VoiceClipCredit("@Misuzugon", VoicePackCredits.PackName),
                new VoiceClipCredit(null, "OpenNSFW SFX")
            ]
        };

        Assert.Equal(
            [
                "Script: Scripter",
                "Performers: Alice, Bob",
                $"Voice Pack: @728kaya, @Misuzugon ({VoicePackCredits.PackName})",
                "Audio: OpenNSFW SFX"
            ],
            scene.Lines);
    }

    [Fact]
    public void Slides_hold_at_most_four_scenes_and_leave_out_scenes_that_credit_nobody() {
        List<SceneCredits> scenes = [.. Enumerable.Range(1, 9).Select(n => new SceneCredits($"S{n}", n == 5 ? [] : ["x"], []))];

        IReadOnlyList<SceneCredits[]> slides = CreditSlides.Paginate(scenes);

        Assert.Equal([4, 4], slides.Select(slide => slide.Length));
        Assert.DoesNotContain(slides.SelectMany(slide => slide), scene => scene.SceneName == "S5");
        Assert.Equal("S6", slides[1][0].SceneName);
    }

    [Fact]
    public void A_slide_is_drawn_at_the_output_frame_size() {
        using var workspace = new TempWorkspace();
        string path = workspace.Path("slide.png");

        CreditSlides.Render(
            [new SceneCredits("星野めりか Scene", ["Scripter"], ["Alice"])], 1, 2, CreditSlides.FrameSize("1280:720"), path);

        using var image = Image.FromFile(path);
        Assert.Equal(new Size(1280, 720), image.Size);
    }

    [Fact]
    public void An_unparseable_resolution_falls_back_to_1080p() {
        Assert.Equal(new Size(1920, 1080), CreditSlides.FrameSize("wide"));
        Assert.Equal(new Size(3840, 2160), CreditSlides.FrameSize("3840:2160"));
    }

    [Fact]
    public void A_still_segment_loops_the_image_for_the_slide_duration() {
        List<string> args = FFmpegArguments.BuildStillSegment("slide.png", "0003.mkv", 1500, new MergeOptions());

        Assert.Equal("1", args[args.IndexOf("-loop") + 1]);
        Assert.Equal("slide.png", args[args.IndexOf("-loop") + 5]);
        Assert.Equal("1.5", args[args.IndexOf("-t") + 1]);
        Assert.EndsWith("format=yuv420p", args[args.IndexOf("-vf") + 1]);
        Assert.Equal("0003.mkv", args[^1]);
    }

    [Fact]
    public void Every_slide_falls_under_one_credits_chapter() {
        IReadOnlyList<Chapter> chapters = ChapterBuilder.FromSegments([
            new EncodedSegment("A.mp4", "0001.mkv", 2000),
            new EncodedSegment("credits001.png", "0002.mkv", 1500, IsCredits: true),
            new EncodedSegment("credits002.png", "0003.mkv", 1500, IsCredits: true)
        ]);

        Assert.Equal([new Chapter("A", 0, 2000), new Chapter(CreditSlides.ChapterName, 2000, 5000)], chapters);
    }

    /// <remarks>
    /// The slides are not scenes, so the script has nothing to line up with them - but the
    /// time they take is still part of the video the script's duration describes.
    /// </remarks>
    [Fact]
    public void The_retime_skips_the_slides_but_counts_their_time() {
        var document = new Funscript { Actions = [new ActionPoint { At = 0, Pos = 0 }], Metadata = new FunscriptMetadata() };

        ScriptRetimer.Result result = ScriptRetimer.Retime(
            document,
            [new SceneSpan("A", 0, 2000)],
            [
                new EncodedSegment("A.mp4", "0001.mkv", 2000),
                new EncodedSegment("credits001.png", "0002.mkv", 1500, IsCredits: true)
            ]);

        Assert.True(result.Applied);
        Assert.Equal(3500, result.TotalDurationMs);
    }

    [Fact]
    public void The_window_starts_with_credits_slides_on() {
        Assert.True(MergeOptions.FromSettings(new AppSettings()).AddCreditsSlides);
        Assert.False(new MergeOptions().AddCreditsSlides);
    }
}
