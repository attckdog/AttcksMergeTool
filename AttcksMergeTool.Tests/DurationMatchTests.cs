using AttcksMergeTool.Services;

namespace AttcksMergeTool.Tests;

public class DurationMatchTests
{
    [Theory]
    [InlineData(600_000, 600_000, DurationFit.Same)]
    [InlineData(600_000, 602_000, DurationFit.Same)]
    [InlineData(600_000, 598_000, DurationFit.Same)]
    [InlineData(600_000, 602_001, DurationFit.Longer)]
    [InlineData(600_000, 560_000, DurationFit.EndsEarly)]
    [InlineData(600_000, 500_000, DurationFit.MuchShorter)]
    public void A_script_is_judged_by_where_it_ends_in_the_video(int videoMs, int scriptMs, DurationFit expected) =>
        Assert.Equal(expected, DurationMatch.Of(videoMs, scriptMs).Fit);

    [Fact]
    public void The_difference_is_described_as_a_length() {
        Assert.Contains("1:40 before", DurationMatch.Of(600_000, 500_000).Description);
        Assert.Contains("1:00:05 longer", DurationMatch.Of(600_000, 4_205_000).Description);
    }
}
