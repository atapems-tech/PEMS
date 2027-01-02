using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The other way: what changed in a definition, as the text of a migration file.</summary>
public sealed partial record DefinitionMigration
{
    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The file that makes <paramref name="now"/> of <paramref name="before"/>, two envelopes (null before: the definition is new); null when they
    /// say the same.</summary>
    public static string? Write(string kind, string key, JsonObject? before, JsonObject now)
    {
        var (own, product) = (Said(now), before is null ? null : Said(before));
        JsonObject Line(string at, string verb, JsonNode? value, string? after)
        {
            var line = new JsonObject { ["kind"] = kind, ["key"] = key };
            if (at.Length > 0) line["at"] = at;
            if (after is not null) line["after"] = after;
            line[verb] = value?.DeepClone() ?? JsonValue.Create(true);
            return line;
        }
        var lines = product is null ? [Line("", "add", own, null)] : ProductLines.Of(own, product, null, "en").Select(l => l.Path).Append(Shared)
            .Where(at => !JsonNode.DeepEquals(ProductLines.ValueAt(own, at), ProductLines.ValueAt(product, at)))
            .Select(at => (At: at, Own: ProductLines.ValueAt(own, at), New: ProductLines.ValueAt(product, at) is null))
            .Select(l => Line(l.At, l.Own is null ? "remove" : l.New ? "add" : "change", l.Own, l.New ? ProductLines.Before(own, l.At) : null)).ToList();
        if (lines.Count == 0) return null;
        var title = now["title"];
        return new JsonObject
        {
            ["title"] = new JsonObject { ["en"] = $"{TextIn(title, "en")} changed", ["fa"] = $"تغییر {TextIn(title, "fa")}" },
            ["back"] = Ways[0], ["changes"] = new JsonArray(lines.ToArray<JsonNode?>()),
        }.ToJsonString(Readable) + "\n";
    }

    // the pieces a definition shares are not among its lines
    private const string Shared = "/payload/" + SharedPieces.Section;

    private static JsonObject Said(JsonObject envelope)
        => new(envelope.Where(p => p.Key is "title" or "description" or "payload" && p.Value is not null).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
}
