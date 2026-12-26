using AttcksMergeTool.Models;
using AttcksMergeTool.Services;
using AttcksMergeTool.Tests.Support;

namespace AttcksMergeTool.Tests;

public class ScriptReaderTests
{
    [Fact]
    public async Task Reads_a_fractional_metadata_duration() {
        // Some editors write the duration in seconds with a fractional part; an integer field
        // would throw on it and the whole script would read as unreadable.
        using var workspace = new TempWorkspace();
        string path = workspace.Path("A.funscript");
        await File.WriteAllTextAsync(path,
            """{"actions":[{"at":0,"pos":0}],"metadata":{"creator":"Someone","duration":120.033}}""");

        Funscript script = await ScriptReader.ReadAsync(path);

        Assert.Equal(120.033, script.Metadata!.Duration);
        Assert.Equal("Someone", script.Metadata.Creator);
    }

    [Fact]
    public async Task Null_entries_are_dropped() {
        using var workspace = new TempWorkspace();
        string path = workspace.Path("A.funscript");
        await File.WriteAllTextAsync(path,
            """{"actions":[null,{"at":5,"pos":10}],"axes":[null,{"id":"R0","actions":[null,{"at":7,"pos":20}]}]}""");

        ScriptOverview overview = await ScriptAnalysis.LoadAsync(new SceneScripts("A", path, []));

        Assert.Equal(["L0", "R0"], overview.Tracks.Select(track => track.Axis));
        Assert.All(overview.Tracks, track => Assert.Single(track.Actions));
    }
}
