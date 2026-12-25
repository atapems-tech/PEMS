using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PEMS.UI.Abstractions;

/// <summary>The one JSON shape of the descriptors: how a form definition is stored in, and loaded from, the database.</summary>
public static class PemsJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        // Stored JSON stays readable in the database (Persian as itself, not \uXXXX). Never embed this output in HTML without encoding it.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
