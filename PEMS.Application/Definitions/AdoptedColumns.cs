using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// <c>storage.adopt.same</c> lists the fields whose column of the adopted table has the name of the field itself (<c>OrderDate</c> of <c>order-date</c>,
/// <c>SupplierId</c> of the lookup <c>supplier</c>), so <c>columns</c> names only the others. The engines are served every column in <c>columns</c>. Pure;
/// tools/unify/adopted_columns.py holds the same rules.
/// </summary>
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

    /// <summary>
    /// Writes the old names of a converted model into <c>columns</c> of its <paramref name="legacy"/>: a field no line names was called <c>orderDate</c> for
    /// <c>order-date</c>, <c>supplierId</c> for the lookup <c>supplier</c>. A field that <c>choices</c> fills has no old name. A name the old table never
    /// had renames nothing.
    /// </summary>
    public static void WriteOldNames(JsonObject? legacy, JsonNode? fields)
    {
        if (legacy?["recordType"] is null || legacy["columns"] is not (null or JsonObject)) return;
        var columns = legacy["columns"]?.DeepClone() as JsonObject ?? [];
        var known = columns.Select(c => Word(c.Value))
            .Concat((legacy["choices"] as JsonArray ?? []).Select(c => Word((c as JsonObject)?["field"]))).ToHashSet();
        var byName = new ModelFieldLines(new JsonObject { ["fields"] = fields?.DeepClone() });
        foreach (var slug in (fields as JsonArray ?? []).Select(f => Word((f as JsonObject)?["slug"])).OfType<string>())
            if (byName.Filled(slug) is var old && old != slug && !known.Contains(slug)) columns[old] ??= slug;
        if (columns.Count > 0) legacy["columns"] = columns;
    }
}
