using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// SCRUM-1111 (ERP finish B3): the whole list of a rows-union: "sort": ["severity", "-date"] instead of "limit".
//
//   { "kind": "grid", "provider": "rows-union", "parameters": { "sources": ["checks-a", "checks-b"], "sort": ["severity", "subject"] } }
//
// "where": "row.employeeId != null" keeps the rows an expression holds for (a condition on a count or another worked-out column, which a source cannot filter by itself).
//
// Every row of every source is read (page by page, at most MaxRows of each), the rows are ordered by the columns of "sort", and the grid's own sort, column filters, quick search and paging
// work on the whole list, as on any other grid source. Without "sort" the union stays what it was: a short pick list in the order of its sources.
public static class RowsUnionList
{
    public const string SortProperty = "sort", WhereProperty = "where";
    public const int MaxWhere = 500;
    private static readonly string[] Roots = ["row"];
    public const int MaxSort = 5, MaxRows = 20000;

    public static void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        if (parameters[SortProperty] is not { } sort)
        {
            if (parameters[WhereProperty] is not null) errors.Add(new("/" + WhereProperty, "overlap", "Def_Err_Overlap", "A where of a union needs a sort: it narrows the whole list."));
            return;
        }
        if (sort is not JsonArray list || list.Count is < 1 or > MaxSort || list.Any(s => !RecordSql.IsName(EntityJson.Str(s)?.TrimStart('-'))))
            errors.Add(new("/" + SortProperty, "wrong-type", "Def_Err_Type", $"sort is a list of 1 to {MaxSort} columns of the rows, with - for descending: the union is then the whole list, sorted, filtered and paged as a grid."));
        if (parameters[WhereProperty] is { } where && !IsWhere(where)) errors.Add(new("/" + WhereProperty, "expression", "Def_Err_Type", "where is an expression over row, a row of the list."));
        if (parameters["limit"] is not null) errors.Add(new("/limit", "overlap", "Def_Err_Overlap", "A union with a sort is the whole list; it has no limit."));
    }

    /// <summary>Whether <paramref name="node"/> is an expression over <c>row</c>, a row of a list.</summary>
    public static bool IsWhere(JsonNode? node) => EntityJson.Str(node) is { Length: > 0 and <= MaxWhere } text && ExpressionCompiler.TryCompile(text, out _, out _, Roots);

    /// <summary>The rows <paramref name="where"/> holds for (all when it is null); a row it cannot be worked out for is left out.</summary>
    public static IEnumerable<IReadOnlyDictionary<string, object?>> Where(IEnumerable<object> rows, string? where, DateTime now)
    {
        var condition = string.IsNullOrEmpty(where) ? null : ExpressionCompiler.Compile(where, Roots);
        foreach (var row in rows.OfType<IReadOnlyDictionary<string, object?>>())
            if (condition is null || Holds(condition, row, now)) yield return row;
    }

    private static bool Holds(CompiledExpression condition, IReadOnlyDictionary<string, object?> row, DateTime now)
    {
        try { return condition.EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?>(row, StringComparer.Ordinal) }, now)); }
        catch (ExpressionException) { return false; }
    }

    /// <summary>The columns of <c>sort</c> as the sort of a grid request.</summary>
    public static IReadOnlyList<GridSort> SortOf(IReadOnlyList<string> names) => names.Select(n => new GridSort(n.TrimStart('-'), n.StartsWith('-'))).ToList();

    /// <summary>The rows the request asks of the whole list: narrowed by its filters and its search, in its order (else <paramref name="sort"/>), cut to its page; with the count of the narrowed rows.</summary>
    public static (IReadOnlyList<object> Items, int Total) Page(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, IReadOnlyList<GridSort> sort, IReadOnlyCollection<string> taken, GridRequest grid)
    {
        var narrowed = NamedRows.Narrow(rows, grid.Search, grid.Filters.Where(f => !taken.Contains(f.Field)));
        return (ComputedSources.Page(narrowed, grid.Sort.Count > 0 ? grid : grid with { Sort = sort }).Cast<object>().ToList(), narrowed.Count);
    }

    /// <summary>Every row of one source for the signed-in user, page by page; no row of a source the user may not read, or that refuses the request.</summary>
    public static async Task<IReadOnlyList<object>> AllAsync(DataSourceExecutor executor, string source, IReadOnlyList<KeyValuePair<string, string?>> passed, string culture, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var rows = new List<object>();
        for (var page = 1; rows.Count < MaxRows; page++)
        {
            var asked = passed.Append(new("pageSize", GridRequest.MaxPageSize.ToString(CultureInfo.InvariantCulture))).Append(new("page", page.ToString(CultureInfo.InvariantCulture)));
            var result = await executor.QueryAsync(source, asked, culture, roles, userName, "core", ct);
            if (result.Status != DataStatus.Ok || result.Items is not { Count: > 0 } items) break;
            rows.AddRange(items);
            if (items.Count < GridRequest.MaxPageSize) break;
        }
        return rows;
    }
}
