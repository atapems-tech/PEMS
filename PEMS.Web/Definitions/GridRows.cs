using System.Globalization;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>The rows of a list that is read whole (a union, a record source, a measure) and then narrowed, sorted and cut to a page as the grid asks.</summary>
public static class GridRows
{
    /// <summary>The rows with a text that contains the quick search (case ignored) and whose columns meet the filters (<see cref="GridFilterMatch"/>).</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Narrow(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, string? search, IEnumerable<GridFilter> filters)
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

    /// <summary>The rows sorted by the grid's sort (empty values first, numbers as numbers, dates as dates, text by the invariant culture) and cut to its page.</summary>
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
            if (IsNumber(x) && IsNumber(y)) return Convert.ToDecimal(x, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(y, CultureInfo.InvariantCulture));
            if (x is DateTime dx && y is DateTime dy) return dx.CompareTo(dy);
            return string.Compare(Convert.ToString(x, CultureInfo.InvariantCulture), Convert.ToString(y, CultureInfo.InvariantCulture), StringComparison.InvariantCulture);
        }

        private static bool IsNumber(object v) => v is byte or short or int or long or decimal or double or float;
    }
}
