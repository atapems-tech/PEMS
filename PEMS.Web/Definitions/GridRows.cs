using System.Globalization;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// The standard grid query over rows that are already in memory (the answer of an operation, the rows of a pipeline): the quick search over the text columns,
/// equality or contained-text filters, one sort and the page. Taken out of <see cref="OperationGridProvider"/>, unchanged, so every provider with finished rows
/// answers the grid the same way.
/// </summary>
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

    /// <summary>
    /// every row of a grid data source, a page at a time and with the rights of the user. When the source refuses, or holds more than <paramref name="most"/>
    /// rows (<see cref="DataStatus.Invalid"/>), the status says it and there are no rows: a list is whole or it is not given.
    /// </summary>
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

    /// <summary>The page of <paramref name="rows"/> the request asks. A filter named in <paramref name="taken"/> was already used by the source of the rows;
    /// <paramref name="search"/> false: so was the search text.</summary>
    public static (IReadOnlyList<object> Items, int Total) Page(IEnumerable<IDictionary<string, object?>> rows, GridRequest grid, IReadOnlySet<string> taken,
        bool search = true, IEnumerable<KeyValuePair<string, string?>>? where = null)
    {
        var query = rows;
        if (search && !string.IsNullOrWhiteSpace(grid.Search))
        {
            var q = grid.Search.Trim();
            query = query.Where(r => r.Values.Any(v => v is string s && s.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }
        foreach (var f in grid.Filters.Where(f => !taken.Contains(f.Field)))
        {
            var field = f.Field; var value = f.Value;
            if (f.Op == "in")   // as the database lists take it
            {
                var listed = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                query = query.Where(r => Text(r, field) is { } held && listed.Contains(held));
                continue;
            }
            query = f.Op == "eq" ? query.Where(r => string.Equals(Text(r, field), value, StringComparison.OrdinalIgnoreCase))
                : query.Where(r => (Text(r, field) ?? "").Contains(value, StringComparison.OrdinalIgnoreCase));
        }
        foreach (var (field, expected) in where ?? []) query = query.Where(r => string.Equals(Text(r, field), expected, StringComparison.OrdinalIgnoreCase));
        var list = query.ToList();
        if (grid.Sort.FirstOrDefault(s => list.Count > 0 && list[0].ContainsKey(s.Field)) is { } sort)
            list = (sort.Descending ? list.OrderByDescending(r => r[sort.Field], Comparer<object?>.Create(Compare))
                : list.OrderBy(r => r[sort.Field], Comparer<object?>.Create(Compare))).ToList();
        var page = Math.Max(1, grid.Page);
        return (list.Skip((page - 1) * grid.PageSize).Take(grid.PageSize).Cast<object>().ToList(), list.Count);
    }

    private static string? Text(IDictionary<string, object?> row, string field) => row.TryGetValue(field, out var v)
        ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

    private static int Compare(object? a, object? b)
        => a is IComparable ca && b is not null && a.GetType() == b.GetType() ? ca.CompareTo(b)
            : string.Compare(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture),
            StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The rows with a text that contains the quick search (case ignored) and whose columns meet the filters
    /// (<see cref="GridFilterMatch"/>).</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Narrow(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, string? search,
        IEnumerable<GridFilter> filters)
    {
        IEnumerable<IReadOnlyDictionary<string, object?>> query = rows;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            query = query.Where(r => r.Values.Any(v => v is string s && s.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }
        foreach (var filter in filters) query = query.Where(r => GridFilterMatch.Holds(r.GetValueOrDefault(filter.Field), filter));
        return query.ToList();
    }

    /// <summary>The rows sorted by the grid's sort (empty values first, numbers as numbers, dates as dates, text by the invariant culture) and cut to its
    /// page.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Page(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, GridRequest grid)
    {
        IEnumerable<IReadOnlyDictionary<string, object?>> sorted = rows;
        IOrderedEnumerable<IReadOnlyDictionary<string, object?>>? ordered = null;
        foreach (var sort in grid.Sort)
        {
            Func<IReadOnlyDictionary<string, object?>, object?> key = r => r.GetValueOrDefault(sort.Field);
            ordered = ordered is null
                ? sort.Descending ? sorted.OrderByDescending(key, ValueOrder.Instance) : sorted.OrderBy(key, ValueOrder.Instance)
                : sort.Descending ? ordered.ThenByDescending(key, ValueOrder.Instance) : ordered.ThenBy(key, ValueOrder.Instance);
        }
        var size = Math.Clamp(grid.PageSize, 1, GridRequest.MaxPageSize);
        return (ordered ?? sorted).Skip((Math.Max(grid.Page, 1) - 1) * size).Take(size).ToList();
    }

    private sealed class ValueOrder : IComparer<object?>
    {
        public static readonly ValueOrder Instance = new();

        public int Compare(object? x, object? y)
        {
            if (x is null or DBNull) return y is null or DBNull ? 0 : -1;
            if (y is null or DBNull) return 1;
            if (IsNumber(x) && IsNumber(y))
                return Convert.ToDecimal(x, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(y, CultureInfo.InvariantCulture));
            if (x is DateTime dx && y is DateTime dy) return dx.CompareTo(dy);
            return string.Compare(Convert.ToString(x, CultureInfo.InvariantCulture), Convert.ToString(y, CultureInfo.InvariantCulture),
                StringComparison.InvariantCulture);
        }

        private static bool IsNumber(object v) => v is byte or short or int or long or decimal or double or float;
    }
}
