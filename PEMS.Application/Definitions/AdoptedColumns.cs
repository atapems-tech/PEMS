using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>A field of an adopted model is the column of the old table with its own name (<c>OrderDate</c> of <c>order-date</c>, <c>SupplierId</c> of the
/// lookup <c>supplier</c>). <c>columns</c> names the others, and <c>own</c> lists the fields that were added later and have a column of their own.
/// <c>system</c> may list the system fields the table keeps under their usual column. Pure;
/// tools/unify/adopted_columns.py holds the same rules.</summary>
public static class AdoptedColumns
{
    public const string Own = "own";

    private const string System = "system";

    // the column a system field of an adopted table usually has
    private static readonly (string Slug, string Column)[] Usual =
        [("created-at", "CreatedDate"), ("created-by", "CreatedBy"), ("is-active", "IsActive"), ("updated-at", "ModifiedDate"), ("updated-by", "ModifiedBy")];

    /// <summary>Writes the column of every field into <c>columns</c> of <paramref name="adopt"/>, where a written column wins. A field of
    /// <paramref name="changed"/> (its type changed) left its column.</summary>
    public static void WriteOut(JsonObject? adopt, JsonNode? fields, JsonNode? changed)
    {
        if (adopt is null) return;
        WriteSystem(adopt);
        var byName = new ModelFieldLines(new JsonObject { ["fields"] = fields?.DeepClone() });
        var left = Words(adopt[Own]).Concat((changed as JsonObject ?? []).Select(c => c.Key));
        var columns = new JsonObject(Slugs(fields).Except(left).Distinct(StringComparer.Ordinal)
            .Select(slug => KeyValuePair.Create(slug, (JsonNode?)ModelFieldLines.Capital(byName.Filled(slug)))));
        foreach (var (slug, column) in adopt["columns"] as JsonObject ?? new JsonObject()) columns[slug] = column?.DeepClone();
        adopt["columns"] = columns;
    }

    /// <summary>Writes a list of <c>system</c> out: the usual column of each field it names, and none for the others. A name that is no system field has no
    /// column either, which the definition check refuses.</summary>
    public static void WriteSystem(JsonObject? adopt)
    {
        if (adopt?[System] is not JsonArray named) return;
        var kept = named.Select(n => Word(n) ?? "").ToHashSet(StringComparer.Ordinal);
        adopt[System] = new JsonObject(Usual.Select(u => KeyValuePair.Create(u.Slug, (JsonNode?)(kept.Remove(u.Slug) ? u.Column : null)))
            .Concat(kept.Select(unknown => KeyValuePair.Create(unknown, (JsonNode?)null))));
    }

    /// <summary>After an edit of the whole model <paramref name="flat"/>: the fields it gives no column are the ones with a column of their own.</summary>
    public static void KeepOwn(JsonObject? adopt, JsonObject flat)
    {
        if (adopt is null) return;
        var columns = (flat["adopt"] as JsonObject)?["columns"] as JsonObject;
        var elsewhere = (columns ?? []).Concat(flat["changed"] as JsonObject ?? []).Select(c => c.Key);
        var own = Slugs(flat["fields"]).Except(elsewhere).ToArray();
        if (own.Length == 0) adopt.Remove(Own); else adopt[Own] = new JsonArray(own.Select(slug => (JsonNode?)slug).ToArray());
    }

    /// <summary>Says that the field <paramref name="slug"/> has a column of its own.</summary>
    public static void AddOwn(JsonObject? adopt, string slug)
    {
        if (adopt is null) return;
        if (adopt[Own] is not JsonArray own) adopt[Own] = own = [];
        if (!own.Any(o => Word(o) == slug)) own.Add(slug);
    }

    private static IEnumerable<string> Words(JsonNode? list) => (list as JsonArray ?? []).Select(Word).OfType<string>();

    private static IEnumerable<string> Slugs(JsonNode? fields)
        => (fields as JsonArray ?? []).OfType<JsonObject>().Select(f => Word(f["slug"])).OfType<string>();
}
