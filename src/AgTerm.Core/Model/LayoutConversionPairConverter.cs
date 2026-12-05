using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgTerm.Core.Model;

/// <summary>Reads layoutConversionPair as an array of strings. Any other shape reads as absent, so
/// a hand-edited value does not fail the whole settings file and the conversion stays automatic.</summary>
public sealed class LayoutConversionPairConverter : JsonConverter<IReadOnlyList<string>?>
{
    public override IReadOnlyList<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var value = JsonDocument.ParseValue(ref reader);
        if (value.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var items = value.RootElement.EnumerateArray().ToList();
        return items.All(item => item.ValueKind == JsonValueKind.String)
            ? items.Select(item => item.GetString()!).ToArray()
            : null;
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<string>? value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value ?? [])
        {
            writer.WriteStringValue(item);
        }
        writer.WriteEndArray();
    }
}
