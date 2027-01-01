using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace PEMS.Web.Api;

/// <summary>The answer of an action as the caller gets it.</summary>
public static class ApiJson
{
    public const string ContentType = "application/json; charset=utf-8";

    public static byte[] Of(HttpContext http, object value)
    {
        var options = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        using var bytes = new MemoryStream();
        // the encoder the framework writes an answer with: letters of every language stay as they are
        using (var writer = new Utf8JsonWriter(bytes, new JsonWriterOptions { Encoder = options.Encoder ?? JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            JsonSerializer.Serialize(writer, value, value.GetType(), options);
        return bytes.ToArray();
    }
}
