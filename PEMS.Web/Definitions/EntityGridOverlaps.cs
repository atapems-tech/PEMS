using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// SCRUM-1350: "over" of an overlap column of the entity grid (EntityGridColumns): which rows a row of the page is compared with.
//   "overlaps": [ { "name": "inConflict", "by": "OwnerId", "start": "PlannedStart", "end": "PlannedFinish", "over": "all" } ]
// "page" (the default): the rows of the page. "all": every row the list holds: the fixed where, the parameters, the filters and the row scope of the request, whatever the page. A page that holds
// the whole list is compared as it is; else the rows whose span touches the span of the page are read once more, without paging.

/// <summary>The rows outside the page an overlap column is compared with.</summary>
public static class EntityGridOverlaps
{
    public const string Over = "over", All = "all", Page = "page";
    private static readonly CatalogInputs Known = CatalogInputs.Of("grid.overlap");

    public static IEnumerable<DefinitionFieldError> Validate(JsonObject overlap, string at)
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
}
