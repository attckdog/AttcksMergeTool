using System.Text.Json;
using System.Text.Json.Serialization;

using AttcksMergeTool.Services;

namespace AttcksMergeTool.Models;

/// <summary>A named marker at a millisecond offset; one is emitted per merged scene.</summary>
public class Bookmark
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("time"), JsonConverter(typeof(TimeConverter))] public int Time { get; set; }

    /// <summary>
    /// Also reads a fraction of a millisecond, or a time as text, which some tools write. Failing on
    /// one would make the whole script unreadable over a marker.
    /// </summary>
    private sealed class TimeConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) {
            switch (reader.TokenType) {
                case JsonTokenType.Number:
                    return (int)Math.Clamp(Math.Round(reader.GetDouble()), int.MinValue, int.MaxValue);
                case JsonTokenType.String:
                    return SceneMarks.ParseTime(reader.GetString()!) ?? -1;
                default:
                    reader.Skip();
                    return -1;
            }
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }
}
