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
        var items = new List<string>();
        foreach (var item in value.RootElement.EnumerateArray())
        {
            if (!TryGetText(item, out var text))
            {
                return null;
            }
            items.Add(text);
        }
        return items.ToArray();
    }

    // The document parses lazily: a string with an unpaired surrogate escape is valid JSON and
    // throws only when its text is read. It can never be a layout identifier, so the value is absent.
    private static bool TryGetText(JsonElement item, out string text)
    {
        text = "";
        if (item.ValueKind != JsonValueKind.String)
        {
            return false;
        }
        try
        {
            text = item.GetString()!;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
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
