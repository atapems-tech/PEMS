using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1429: <c>storage.adopt.same</c> lists the fields whose column of the adopted table has the name of the field itself (<c>OrderDate</c> of <c>order-date</c>, <c>SupplierId</c> of the lookup
/// <c>supplier</c>), so <c>columns</c> names only the others. The engines are served every column in <c>columns</c>. Pure; whole_storage of tools/unify/model_sections.py is the same rule.
/// </summary>
public static class AdoptedColumns
{
    public const string Same = "same";

    /// <summary>Writes the columns of <c>same</c> into <c>columns</c> of <paramref name="adopt"/>, where a written column wins.</summary>
    public static void WriteOut(JsonObject? adopt, JsonNode? fields)
    {
        if (adopt?[Same] is not JsonArray same) return;
        var lookups = (fields as JsonArray ?? []).OfType<JsonObject>().Where(f => ModelFieldLines.Str(f["type"]) == "lookup").Select(f => ModelFieldLines.Str(f["slug"])).ToHashSet(StringComparer.Ordinal);
        var columns = new JsonObject(same.Select(ModelFieldLines.Str).OfType<string>().Distinct(StringComparer.Ordinal)
            .Select(slug => KeyValuePair.Create(slug, (JsonNode?)(string.Concat(slug.Split('-').Select(ModelFieldLines.Capital)) + (lookups.Contains(slug) ? "Id" : "")))));
        foreach (var (slug, column) in adopt["columns"] as JsonObject ?? new JsonObject()) columns[slug] = column?.DeepClone();
        adopt["columns"] = columns;
        adopt.Remove(Same);
    }
}
