using AttcksMergeTool.UI;

namespace AttcksMergeTool.Tests;

public class TipsTests
{
    [Fact]
    public void A_long_tip_is_wrapped_between_words_and_loses_none() {
        string text = string.Join(' ', Enumerable.Range(0, 60).Select(i => "word" + i));
        string[] lines = Tips.Wrap(text).Split(Environment.NewLine);

        Assert.All(lines, line => Assert.InRange(line.Length, 1, 72));
        Assert.Equal(text, string.Join(' ', lines));
    }

    [Fact]
    public void Lines_of_its_own_are_kept_and_a_long_path_is_not_broken() {
        string path = @"C:\" + new string('x', 100);

        Assert.Equal(["One", "", path], Tips.Wrap($"One\n\r\n{path}").Split(Environment.NewLine));
    }
}
