using System.Text.Json;
using System.Text.Json.Serialization;

namespace AttcksMergeTool.Models;

/// <summary>Optional descriptive block written into the merged funscript.</summary>
/// <remarks>
/// Every member is nullable so that unset fields are omitted from the output by
/// <see cref="JsonIgnoreCondition.WhenWritingNull"/> rather than written as empty values.
/// </remarks>
public class FunscriptMetadata
{
    [JsonPropertyName("creator")] public string? Creator { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("duration")] public double Duration { get; set; }
    [JsonPropertyName("license")] public string? License { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
    [JsonPropertyName("performers")] public List<string>? Performers { get; set; }
    [JsonPropertyName("tags")] public List<string>? Tags { get; set; }
    [JsonPropertyName("title")] public string? Title { get; set; }
    [JsonPropertyName("type")] public string? Type { get; set; }

    /// <summary>
    /// OpenFunscripter's chapters and bookmarks, kept as they were written: tools differ in how they
    /// write them, and one odd entry must not make the whole script unreadable. See
    /// <see cref="Services.SceneMarks"/>.
    /// </summary>
    [JsonPropertyName("chapters")] public JsonElement? Chapters { get; set; }

    /// <inheritdoc cref="Chapters"/>
    [JsonPropertyName("bookmarks")] public JsonElement? Bookmarks { get; set; }
}
