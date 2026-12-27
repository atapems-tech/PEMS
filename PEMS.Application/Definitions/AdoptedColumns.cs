using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary><c>storage.adopt.same</c> lists the fields whose column of the adopted table has the name of the field itself (<c>OrderDate</c> of
/// <c>order-date</c>, <c>SupplierId</c> of the lookup <c>supplier</c>), so <c>columns</c> names only the others. Pure; tools/unify/adopted_columns.py holds the
/// same rules.</summary>
public static class AdoptedColumns
{
    public const string Same = "same";

    /// <summary>Writes the columns of <c>same</c> into <c>columns</c> of <paramref name="adopt"/>, where a written column wins.</summary>
    public static void WriteOut(JsonObject? adopt, JsonNode? fields)
    {
        if (adopt?[Same] is not JsonArray same) return;
        var byName = new ModelFieldLines(new JsonObject { ["fields"] = fields?.DeepClone() });
        var columns = new JsonObject(same.Select(Word).OfType<string>().Distinct(StringComparer.Ordinal)
            .Select(slug => KeyValuePair.Create(slug, (JsonNode?)ModelFieldLines.Capital(byName.Filled(slug)))));
        foreach (var (slug, column) in adopt["columns"] as JsonObject ?? new JsonObject()) columns[slug] = column?.DeepClone();
        adopt["columns"] = columns;
        adopt.Remove(Same);
    }
}
