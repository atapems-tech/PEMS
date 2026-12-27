using System.Text.Json;

namespace PEMS.Web.Controllers;

/// <summary>The values of an action posted as JSON: the scalars of the top-level object as text (objects and arrays are ignored, never flattened), at most
/// 100 names.</summary>
public static class ActionValues
{
    public static Dictionary<string, string?> FromJson(JsonElement? body)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (body is not { ValueKind: JsonValueKind.Object } obj) return values;
        foreach (var p in obj.EnumerateObject().Take(100))
        {
            if (p.Name is "__RequestVerificationToken" or "returnUrl") continue;
            values[p.Name] = p.Value.ValueKind switch
            {
                JsonValueKind.String => p.Value.GetString(),
                JsonValueKind.Number => p.Value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => null
            };
            if (p.Value.ValueKind == JsonValueKind.Array)
                values[p.Name] = string.Join(",", p.Value.EnumerateArray().Where(e => e.ValueKind is JsonValueKind.String or JsonValueKind.Number).Take(500)
                    .Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.GetRawText()));
            else if (p.Value.ValueKind == JsonValueKind.Object) values.Remove(p.Name);
        }
        return values;
    }
}
