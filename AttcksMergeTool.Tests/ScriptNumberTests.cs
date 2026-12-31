using System.Text.Json;

using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

/// <summary>Scripts as other tools really write them, which are not always the whole numbers the format asks for.</summary>
public class ScriptNumberTests
{
    [Fact]
    public async Task Decimal_times_and_positions_are_rounded() {
        Funscript script = await ReadAsync("""{"actions":[{"at":47.9998779296875,"pos":10},{"at":320262.0,"pos":99.5},{"at":1e3,"pos":5}]}""");

        Assert.Equal([(48, 10), (320_262, 100), (1000, 5)], script.Actions!.Select(action => (action.At, action.Pos)));
    }

    [Fact]
    public async Task Numbers_written_as_text_are_read() {
        Funscript script = await ReadAsync("""{"range":"100","actions":[{"at":"1500.4","pos":"20"}]}""");

        Assert.Equal(100, script.Range);
        Assert.Equal((1500, 20), (script.Actions![0].At, script.Actions[0].Pos));
    }

    [Fact]
    public async Task A_keyframe_with_an_impossible_time_is_left_out_and_the_rest_kept() {
        Funscript script = await ReadAsync("""
            {"actions":[{"at":0,"pos":0},{"at":1e40,"pos":3}],"axes":[{"id":"L2","actions":[{"at":159926,"pos":50},{"at":-9223372036854775808,"pos":28}]}]}
            """);

        Assert.Equal([0], script.Actions!.Select(action => action.At));
        Assert.Equal([159_926], script.Axes![0].Actions!.Select(action => action.At));
    }

    [Theory]
    [InlineData("""{"actions":[{"at":"soon","pos":1}]}""")]
    [InlineData("""{"actions":[{"at":{},"pos":1}]}""")]
    public async Task What_is_no_number_at_all_is_still_an_error(string json) =>
        await Assert.ThrowsAsync<JsonException>(() => ReadAsync(json));

    [Fact]
    public void Numbers_are_written_plainly() =>
        Assert.Equal("""{"at":48,"pos":10}""", JsonSerializer.Serialize(new ActionPoint { At = 48, Pos = 10 }));

    private static async Task<Funscript> ReadAsync(string json) {
        string path = Path.GetTempFileName();
        try {
            await File.WriteAllTextAsync(path, json);
            return await ScriptReader.ReadAsync(path);
        } finally {
            File.Delete(path);
        }
    }
}
