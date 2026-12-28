using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// the user's filter and sort of a record grid by a column the database cannot compare: a computed column without a SQL form (RecordComputedSql), a label two
// lookups away, a count of the rows of another source; no input to write. The rows the other conditions keep are read page by page, with every column worked
// out as always, then narrowed, ordered and cut to the page in memory. So the values compared are the ones the reader sees. Only while such a filter or sort is
// on, and for at most MaxRows rows: above that the list asks for another filter first.
public static class RecordWholeList
{
    public const int MaxRows = 5000;

    /// <summary>The columns a source adds to its fields, by their names: lookups, counts, counts of a source, labels and computed columns.</summary>
    public static IReadOnlyList<string> Added(IReadOnlyDictionary<string, string?> parameters)
    {
        var names = new List<string>();
        foreach (var list in new[] { "lookups", "counts", RecordSourceCounts.Property, RecordNearest.Property, "labels", "computed" })
            foreach (var column in (parameters.GetValueOrDefault(list) is { Length: > 0 } json ? JsonNode.Parse(json) as JsonArray ?? [] : [])
                .OfType<JsonObject>())
            {
                if (Str(column["name"]) is { } name) names.Add(name);
                if (column["columns"] is JsonObject several) names.AddRange(several.Select(c => c.Key));   // a lookup of several columns
            }
        return names;
    }

    /// <summary>
    /// The answer to <paramref name="request"/> when a column of <paramref name="worked"/> is filtered or sorted: <paramref name="read"/> answers one page of
    /// the list without them.
    /// <paramref name="sort"/> is the order asked, by names the rows have.
    /// </summary>
    public static async Task<(IReadOnlyList<object> Items, int Total)> ReadAsync(GridDataRequest request, IReadOnlyCollection<string> worked,
        IReadOnlyList<GridSort> sort,
        Func<GridDataRequest, Task<(IReadOnlyList<object> Items, int Total)>> read)
    {
        string? Worked(string name) => worked.FirstOrDefault(w => string.Equals(w, name, StringComparison.OrdinalIgnoreCase));
        var mine = request.Grid.Filters.Where(f => Worked(f.Field) is not null).Select(f => f with { Field = Worked(f.Field)! }).ToList();
        var others = request.Grid with { PageSize = GridRequest.MaxPageSize, Sort = [],
            Filters = request.Grid.Filters.Where(f => Worked(f.Field) is null).ToList() };
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        for (var page = 1; ; page++)
        {
            var (items, total) = await read(request with { Grid = others with { Page = page } });
            if (total > MaxRows)
                throw new GridQueryException($"A list of more than {MaxRows} rows cannot be filtered or sorted by this column; "
                    + "filter by another column first.");
            rows.AddRange(items.OfType<IReadOnlyDictionary<string, object?>>());
            if (items.Count < GridRequest.MaxPageSize || rows.Count >= total) break;
        }
        var kept = GridRows.Narrow(rows, null, mine);
        return (GridRows.Page(kept, request.Grid with { Sort = sort }).Cast<object>().ToList(), kept.Count);
    }
}
