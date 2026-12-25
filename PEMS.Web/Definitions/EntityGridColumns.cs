using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the read-time columns of the entity grid (<see cref="EntityGridProvider"/>), kept here so the provider only calls them.
/// <para>A <c>computed</c> column that is not sortable may read the read-time columns of the same data source too (the names of its <c>lookups</c>, <c>labels</c>, <c>counts</c>,
/// <c>joins</c> and <c>overlaps</c>), not only its fields: <c>"expression": "isEmpty(tag) ? WorkOrderNumber : WorkOrderNumber + ' - ' + tag"</c>. A sortable one runs in the database
/// and reads fields only, as before.</para>
/// </summary>
public static class EntityGridColumns
{
    private static readonly string[] ColumnLists = ["lookups", "labels", "counts", "joins", "overlaps"];

    /// <summary>The names of the read-time columns of a data source (see the class comment), from its parameters as a definition holds them.</summary>
    public static IReadOnlyList<string> Names(JsonObject? parameters)
        => ColumnLists.SelectMany(list => (parameters?[list] as JsonArray ?? []).OfType<JsonObject>().Select(c => EntityJson.Str(c["name"]))).OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The same names from the parameters as a request carries them (each list as JSON text).</summary>
    public static IReadOnlyList<string> Names(IReadOnlyDictionary<string, string?> parameters)
    {
        var all = new JsonObject();
        foreach (var list in ColumnLists)
            if (Parse(parameters.GetValueOrDefault(list)) is { } array) all[list] = array;
        return Names(all);
    }

    private static JsonArray? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json) as JsonArray; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
