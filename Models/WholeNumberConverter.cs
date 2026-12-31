using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AttcksMergeTool.Models;

/// <summary>
/// Reads a whole number that a tool wrote as a decimal or as text, rounding it. Failing on one would
/// make the whole script unreadable. It is written back as a plain whole number.
/// </summary>
public sealed class WholeNumberConverter : JsonConverter<int>
{
    /// <summary>
    /// Given for a number no script can mean, such as the -9223372036854776000 some tools write for
    /// a time they failed to work out.
    /// </summary>
    public const int Unusable = int.MinValue;

    public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) {
        double value;

        if (reader.TokenType == JsonTokenType.Number) {
            value = reader.GetDouble();
        } else if (reader.TokenType != JsonTokenType.String
                   || !double.TryParse(reader.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) {
            throw new JsonException();
        }

        value = Math.Round(value, MidpointRounding.AwayFromZero);

        return value is > int.MinValue and <= int.MaxValue ? (int)value : Unusable;
    }

    public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
}
