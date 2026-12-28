using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PEMS.UI.Abstractions;

/// <summary>Reads a value written as a text, a number or true/false as its text, so a form field takes the same default as its model field.</summary>
public sealed class ValueAsText : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.True => "true",
        JsonTokenType.False => "false",
        JsonTokenType.Number => reader.GetDecimal().ToString(CultureInfo.InvariantCulture),
        _ => reader.GetString(),
    };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}
