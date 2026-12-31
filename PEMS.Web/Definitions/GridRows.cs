using System.Globalization;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>The standard grid query over rows that are already in memory (the answer of an operation, the rows of a pipeline): the quick search over the text
/// columns, the filters, the sorts and the page, the same way for every provider with finished rows.</summary>
public static class GridRows
{
    /// <summary>A row a grid provider answered, as columns by name (an object that is not a dictionary: its properties, first letter lower-case).</summary>
    public static Dictionary<string, object?> Of(object row) => row switch
    {
        IReadOnlyDictionary<string, object?> columns => new Dictionary<string, object?>(columns, StringComparer.Ordinal),
        IDictionary<string, object?> columns => new Dictionary<string, object?>(columns, StringComparer.Ordinal),
        _ => row.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0)
            .ToDictionary(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..], p => p.GetValue(row), StringComparer.Ordinal),
    };

    /// <summary>Every row of a grid data source, a page at a time and with the rights of the user.</summary>
    public static async Task<(DataStatus Status, List<object> Rows)> EveryAsync(DataSourceExecutor data, string key, string culture,
        IReadOnlyCollection<string> roles, string? userName, string appKey, CancellationToken ct,
        int most = int.MaxValue)
    {
        var rows = new List<object>();
        for (var page = 1; ; page++)
        {
            var query = new List<KeyValuePair<string, string?>> { new("page", page.ToString(CultureInfo.InvariantCulture)),
                new("pageSize", GridRequest.MaxPageSize.ToString(CultureInfo.InvariantCulture)) };
            var result = await data.QueryAsync(key, query, culture, roles, userName, appKey, ct);
            if (result.Status != DataStatus.Ok) return (result.Status, []);
            if (result.Total > most) return (DataStatus.Invalid, []);
            rows.AddRange(result.Items ?? []);
            if (result.Items is not { Count: > 0 } || rows.Count >= result.Total) return (DataStatus.Ok, rows);
        }
    }

    /// <summary>The page of finished rows a provider answers: the search, the filters under the headers and the sort. <paramref name="taken"/> are the names
    /// whose value (<c>eq</c>) the provider read itself.</summary>
    public static (IReadOnlyList<object> Items, int Total) Answer(IEnumerable<IDictionary<string, object?>> rows, GridRequest grid, params string[] taken)
        => Page(rows, grid with { Filters = grid.Filters.Where(f => f.Op != "eq" || !taken.Contains(f.Field, StringComparer.OrdinalIgnoreCase)).ToList() },
            new HashSet<string>());

    public static (IReadOnlyList<object> Items, int Total) Page(IEnumerable<IDictionary<string, object?>> rows, GridRequest grid, IReadOnlySet<string> taken,
        bool search = true)
    {
        var all = rows.Select(r => r as IReadOnlyDictionary<string, object?> ?? new Dictionary<string, object?>(r, StringComparer.Ordinal)).ToList();
        var kept = Narrow(all, search ? grid.Search : null, grid.Filters.Where(f => !taken.Contains(f.Field)));
        return (Page(kept, grid).Cast<object>().ToList(), kept.Count);
    }

    /// <summary>The rows with a text that contains the quick search (case ignored; the address of a button, a column named ...Url, is no text of the row) and
    /// whose columns meet the filters (<see cref="GridFilterMatch"/>).</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Narrow(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, string? search,
        IEnumerable<GridFilter> filters)
    {
        IEnumerable<IReadOnlyDictionary<string, object?>> query = rows;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            query = query.Where(r => r.Any(c => c.Value is string s && !c.Key.EndsWith("Url", StringComparison.Ordinal)
                && s.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }
        foreach (var filter in filters) query = query.Where(r => GridFilterMatch.Holds(r.GetValueOrDefault(filter.Field), filter));
        return query.ToList();
    }

    /// <summary>The rows sorted by the grid's sort (<see cref="ByValue"/>) and cut to its page.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Page(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, GridRequest grid)
    {
        IEnumerable<IReadOnlyDictionary<string, object?>> sorted = rows;
        IOrderedEnumerable<IReadOnlyDictionary<string, object?>>? ordered = null;
        foreach (var sort in grid.Sort)
        {
            Func<IReadOnlyDictionary<string, object?>, object?> key = r => r.GetValueOrDefault(sort.Field);
            ordered = ordered is null
                ? sort.Descending ? sorted.OrderByDescending(key, ByValue) : sorted.OrderBy(key, ByValue)
                : sort.Descending ? ordered.ThenByDescending(key, ByValue) : ordered.ThenBy(key, ByValue);
        }
        var size = Math.Clamp(grid.PageSize, 1, GridRequest.MaxPageSize);
        return (ordered ?? sorted).Skip((Math.Max(grid.Page, 1) - 1) * size).Take(size).ToList();
    }

    /// <summary>The order of two values: an empty one first, numbers and dates as such, a text by the alphabet of the reader, its case ignored.</summary>
    public static readonly Comparer<object?> ByValue = Comparer<object?>.Create((a, b) =>
        a is null or DBNull || b is null or DBNull ? (a is null or DBNull ? 0 : 1) - (b is null or DBNull ? 0 : 1)
        : a is DateTime da && b is DateTime db ? da.CompareTo(db)
        : a is not string && b is not string && RowsPipelineStages.Number(a) is { } na && RowsPipelineStages.Number(b) is { } nb ? na.CompareTo(nb)
        : string.Compare(RowsPipelineStages.Text(a), RowsPipelineStages.Text(b), StringComparison.CurrentCultureIgnoreCase));
}
