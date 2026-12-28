using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>A field of an adopted model is the column of the old table with its own name (<c>OrderDate</c> of <c>order-date</c>, <c>SupplierId</c> of the
/// lookup <c>supplier</c>). <c>columns</c> names the others, and <c>own</c> lists the fields that were added later and have a column of their own. Pure;
/// tools/unify/adopted_columns.py holds the same rules.</summary>
public static class AdoptedColumns
{
    public const string Own = "own";

    // the fields with their own name in a list of names: only until every file and every stored model is written the short way
    private const string Same = "same";

    /// <summary>Writes the column of every field into <c>columns</c> of <paramref name="adopt"/>, where a written column wins. A field of
    /// <paramref name="changed"/> (its type changed) left its column.</summary>
    public static void WriteOut(JsonObject? adopt, JsonNode? fields, JsonNode? changed)
    {
        if (adopt is null) return;
        var byName = new ModelFieldLines(new JsonObject { ["fields"] = fields?.DeepClone() });
        var left = Words(adopt[Own]).Concat((changed as JsonObject ?? []).Select(c => c.Key));
        var named = adopt[Same] is JsonArray same ? Words(same) : Slugs(fields).Except(left);
        var columns = new JsonObject(named.Distinct(StringComparer.Ordinal)
            .Select(slug => KeyValuePair.Create(slug, (JsonNode?)ModelFieldLines.Capital(byName.Filled(slug)))));
        foreach (var (slug, column) in adopt["columns"] as JsonObject ?? new JsonObject()) columns[slug] = column?.DeepClone();
        adopt["columns"] = columns;
        adopt.Remove(Same);
    }

    /// <summary>After an edit of the whole model <paramref name="flat"/>: the fields it gives no column are the ones with a column of their own.</summary>
    public static void KeepOwn(JsonObject? adopt, JsonObject flat)
    {
        if (adopt is null || adopt.ContainsKey(Same)) return;
        var columns = (flat["adopt"] as JsonObject)?["columns"] as JsonObject;
        var elsewhere = (columns ?? []).Concat(flat["changed"] as JsonObject ?? []).Select(c => c.Key);
        var own = Slugs(flat["fields"]).Except(elsewhere).ToArray();
        if (own.Length == 0) adopt.Remove(Own); else adopt[Own] = new JsonArray(own.Select(slug => (JsonNode?)slug).ToArray());
    }

    /// <summary>Says that the field <paramref name="slug"/> has a column of its own.</summary>
    public static void AddOwn(JsonObject? adopt, string slug)
    {
        if (adopt is null || adopt.ContainsKey(Same)) return;
        if (adopt[Own] is not JsonArray own) adopt[Own] = own = [];
        if (!own.Any(o => Word(o) == slug)) own.Add(slug);
    }

    private static IEnumerable<string> Words(JsonNode? list) => (list as JsonArray ?? []).Select(Word).OfType<string>();

    private static IEnumerable<string> Slugs(JsonNode? fields)
        => (fields as JsonArray ?? []).OfType<JsonObject>().Select(f => Word(f["slug"])).OfType<string>();
}
