using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): two read-time parts of the entity grid (<see cref="EntityGridProvider"/>), kept here so the provider only calls them.
/// <para><c>"overlaps": [ { "name": "inConflict", "by": "AssignedEmployeeId", "start": "PlannedStart", "end": "PlannedFinish", "except": { "Status": ["Cancelled", "Rejected"] } } ]</c> adds a
/// yes/no column: whether the row's start–end span overlaps the span of another row of this page with the same <c>by</c> value (the rule of <see cref="ModelViews.Conflicts"/>: a row
/// without a <c>by</c> value, a start or an end is never in conflict, and an excepted row neither gets nor causes one). <c>by</c>, <c>start</c>, <c>end</c> and the fields of <c>except</c>
/// are fields of the data source; only the rows of the page are compared, or with <c>"over": "all"</c> every row the list holds, whatever the page (SCRUM-1350, <see cref="EntityGridOverlaps"/>).</para>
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

    /// <summary>The checks of <c>overlaps</c>: a list of rules, each with a name of its own and <c>by</c>, <c>start</c>, <c>end</c> (and the fields of <c>except</c>) among the fields.</summary>
    public static IEnumerable<DefinitionFieldError> Validate(JsonObject parameters, IReadOnlyList<string> fields, string keyProperty)
    {
        if (parameters["overlaps"] is not { } node) yield break;
        if (node is not JsonArray overlaps) { yield return new("/overlaps", "wrong-type", "Def_Err_Type", "overlaps is a list of { name, by, start, end, except }."); yield break; }
        for (var i = 0; i < overlaps.Count; i++)
        {
            var at = $"/overlaps/{i}";
            if (overlaps[i] is not JsonObject o) { yield return new(at, "wrong-type", "Def_Err_Type", "An overlap column is an object { name, by, start, end, except }."); continue; }
            foreach (var error in EntityGridOverlaps.Validate(o, at)) yield return error;   // SCRUM-1350
            var name = EntityJson.Str(o["name"]);
            if (string.IsNullOrWhiteSpace(name)) yield return new($"{at}/name", "required", "Def_Err_Required", "An overlap column needs a name (the column key).");
            else if (fields.Append(keyProperty).Any(f => string.Equals(EntityCatalog.Camel(f), name, StringComparison.OrdinalIgnoreCase)))
                yield return new($"{at}/name", "duplicate", "Def_Err_Type", $"'{name}' is the key of a field; an overlap column has a name of its own.");
            if (Rule(o) is not { } rule) { yield return new(at, "wrong-type", "Def_Err_Type", "An overlap column needs by, start and end (field names); except is an object of value lists."); continue; }
            foreach (var (part, field) in new[] { ("by", EntityJson.Str(o["by"])!), ("start", EntityJson.Str(o["start"])!), ("end", EntityJson.Str(o["end"])!) })
                if (!fields.Contains(field, StringComparer.Ordinal)) yield return new($"{at}/{part}", "not-exposed", "Def_Err_NotReadable", $"'{field}' is not one of the fields of this data source.");
            foreach (var field in (o["except"] as JsonObject)?.Select(e => e.Key) ?? [])
                if (!fields.Contains(field, StringComparer.Ordinal)) yield return new($"{at}/except/{field}", "not-exposed", "Def_Err_NotReadable", $"'{field}' is not one of the fields of this data source.");
        }
    }

    /// <summary>
    /// Adds the overlap columns to the rows of a page (<paramref name="overlapsJson"/> is the parameter as the request carries it). <paramref name="others"/> holds, by the name of a column, the
    /// rows outside the page its rule compares too (<see cref="EntityGridOverlaps.OthersAsync"/>); they only cause marks, they are not shown.
    /// </summary>
    public static void Overlaps(string? overlapsJson, List<Dictionary<string, object?>> items, IReadOnlyDictionary<string, List<Dictionary<string, object?>>>? others = null)
    {
        if (Parse(overlapsJson) is not { } overlaps || items.Count == 0) return;
        var window = new ViewWindow(DateTime.MinValue, DateTime.MaxValue);   // every row of the page counts
        foreach (var o in overlaps.OfType<JsonObject>())
        {
            if (EntityJson.Str(o["name"]) is not { Length: > 0 } name || Rule(o) is not { } rule) continue;
            var flags = ModelViews.Conflicts(others?.GetValueOrDefault(name) is { Count: > 0 } outside ? [.. items, .. outside] : items, rule, window);
            for (var i = 0; i < items.Count; i++) items[i][name] = flags[i];
        }
    }

    // the rule of a column, over the row keys of the grid (camel case): the definition names the fields as the entity does
    private static ConflictRule? Rule(JsonObject o)
    {
        if (EntityJson.Str(o["by"]) is not { Length: > 0 } by || EntityJson.Str(o["start"]) is not { Length: > 0 } start || EntityJson.Str(o["end"]) is not { Length: > 0 } end) return null;
        var rule = new JsonObject { ["overlap"] = EntityCatalog.Camel(by), ["start"] = EntityCatalog.Camel(start), ["end"] = EntityCatalog.Camel(end) };
        switch (o["except"])
        {
            case null: break;
            case JsonObject except:
                var keyed = new JsonObject();
                foreach (var (field, values) in except) keyed[EntityCatalog.Camel(field)] = values?.DeepClone();
                rule["except"] = keyed;
                break;
            default: return null;
        }
        return ConflictRule.Parse(rule);
    }

    private static JsonArray? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json) as JsonArray; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
