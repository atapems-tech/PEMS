using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// The overlap columns of a grid (SCRUM-1250; SCRUM-1398: also of the record grid):
//   "overlaps": [ { "name": "inConflict", "by": "owner", "start": "planned-start", "end": "planned-finish", "except": { "status": ["cancelled"] }, "over": "all" } ]
// adds a yes/no column: whether the span of the row touches the span of another row with the same "by" value (the rule of ModelViews.Conflicts: a row without a "by" value, a start or an end is never
// in conflict, and an excepted row neither gets nor causes one). by, start, end and the fields of except are fields of the source.
// SCRUM-1350, "over": which rows a row of the page is compared with.
// "page" (the default): the rows of the page. "all": every row the list holds: the fixed where, the parameters, the filters and the row scope of the request, whatever the page. A page that holds
// the whole list is compared as it is; else the rows whose span touches the span of the page are read once more, without paging.

/// <summary>The overlap columns of a grid: their checks, the rows outside the page they are compared with, and the marks.</summary>
public static class GridOverlaps
{
    public const string Over = "over", All = "all", Page = "page";
    private static readonly CatalogInputs Known = CatalogInputs.Of("grid.overlap");

    public const string Key = "overlaps";

    private static IEnumerable<DefinitionFieldError> Validate(JsonObject overlap, string at)
    {
        foreach (var name in Known.Unknown(overlap)) yield return new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of an overlap column.");
        if (overlap[Over] is { } over && EntityJson.Str(over) is not (All or Page)) yield return new($"{at}/{Over}", "wrong-type", "Def_Err_Type", "over is all (every row the list holds) or page (the default).");
    }

    /// <summary>The request that reads the rows a column is compared with: the same list without paging, only the rows whose span touches the span of the page; null when no row of the page has a span.</summary>
    public static GridRequest? Asked(JsonObject overlap, IReadOnlyList<Dictionary<string, object?>> items, GridRequest grid)
    {
        if (EntityJson.Str(overlap["start"]) is not { Length: > 0 } start || EntityJson.Str(overlap["end"]) is not { Length: > 0 } end) return null;
        var (from, to) = (EntityCatalog.Camel(start), EntityCatalog.Camel(end));
        var spans = items.Select(r => (Start: ModelViews.Time(r.GetValueOrDefault(from)), End: ModelViews.Time(r.GetValueOrDefault(to)))).Where(s => s.Start is not null && s.End is not null).ToList();
        if (spans.Count == 0) return null;
        static string Text(DateTime? time) => time!.Value.ToString("s", CultureInfo.InvariantCulture);
        return grid with
        {
            Page = 1, PageSize = int.MaxValue, Sort = [],
            Filters = [.. grid.Filters, new GridFilter(from, "lt", Text(spans.Max(s => s.End))), new GridFilter(to, "gt", Text(spans.Min(s => s.Start)))],
        };
    }

    /// <summary>For each column that compares the whole list: the rows of the list that are not on the page. Empty when the page holds them all.</summary>
    public static async Task<IReadOnlyDictionary<string, List<Dictionary<string, object?>>>> OthersAsync(string? overlapsJson, List<Dictionary<string, object?>> items, int total, GridRequest grid, string key,
        Func<GridRequest, Task<List<Dictionary<string, object?>>>> read)
    {
        var others = new Dictionary<string, List<Dictionary<string, object?>>>(StringComparer.Ordinal);
        if (items.Count == 0 || items.Count >= total || JsonNode.Parse(overlapsJson ?? "[]") is not JsonArray overlaps) return others;
        var shown = items.Select(r => EntityJson.Show(r.GetValueOrDefault(key))).ToHashSet(StringComparer.Ordinal);
        foreach (var overlap in overlaps.OfType<JsonObject>().Where(o => EntityJson.Str(o[Over]) == All))
            if (EntityJson.Str(overlap["name"]) is { Length: > 0 } name && Asked(overlap, items, grid) is { } asked)
                others[name] = (await read(asked)).Where(r => !shown.Contains(EntityJson.Show(r.GetValueOrDefault(key)))).ToList();
        return others;
    }

    /// <summary>The checks of <c>overlaps</c>: a list of rules, each with a name of its own and <c>by</c>, <c>start</c>, <c>end</c> (and the fields of <c>except</c>) among the fields.</summary>
    public static IEnumerable<DefinitionFieldError> Validate(JsonObject? parameters, IReadOnlyList<string> fields, string keyProperty)
    {
        if (parameters?[Key] is not { } node) yield break;
        if (node is not JsonArray overlaps) { yield return new("/overlaps", "wrong-type", "Def_Err_Type", "overlaps is a list of { name, by, start, end, except }."); yield break; }
        for (var i = 0; i < overlaps.Count; i++)
        {
            var at = $"/overlaps/{i}";
            if (overlaps[i] is not JsonObject o) { yield return new(at, "wrong-type", "Def_Err_Type", "An overlap column is an object { name, by, start, end, except }."); continue; }
            foreach (var error in Validate(o, at)) yield return error;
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
    /// rows outside the page its rule compares too (<see cref="OthersAsync"/>); they only cause marks, they are not shown.
    /// </summary>
    public static void Mark(string? overlapsJson, List<Dictionary<string, object?>> items, IReadOnlyDictionary<string, List<Dictionary<string, object?>>>? others = null)
    {
        if (JsonNode.Parse(overlapsJson ?? "[]") is not JsonArray overlaps || items.Count == 0) return;
        var window = new ViewWindow(DateTime.MinValue, DateTime.MaxValue);   // every row of the page counts
        foreach (var o in overlaps.OfType<JsonObject>())
        {
            if (EntityJson.Str(o["name"]) is not { Length: > 0 } name || Rule(o) is not { } rule) continue;
            var flags = ModelViews.Conflicts(others?.GetValueOrDefault(name) is { Count: > 0 } outside ? [.. items, .. outside] : items, rule, window);
            for (var i = 0; i < items.Count; i++) items[i][name] = flags[i];
        }
    }

    // the rule of a column, over the row keys of the grid: a slug as it is, a property in camel case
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
}
