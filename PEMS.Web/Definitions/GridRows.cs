using System.Globalization;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// The standard grid query over rows that are already in memory (the answer of an operation, the rows of a pipeline): the quick search over the text columns, equality or contained-text filters, one sort
/// and the page. SCRUM-1089: taken out of <see cref="OperationGridProvider"/>, unchanged, so every provider with finished rows answers the grid the same way.
/// </summary>
public static class GridRows
{
    /// <summary>A row a grid provider answered, as columns by name (an object that is not a dictionary: its properties, first letter lower-case).</summary>
    public static Dictionary<string, object?> Of(object row) => row switch
    {
        IReadOnlyDictionary<string, object?> columns => new Dictionary<string, object?>(columns, StringComparer.Ordinal),
        IDictionary<string, object?> columns => new Dictionary<string, object?>(columns, StringComparer.Ordinal),
        _ => row.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).ToDictionary(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..], p => p.GetValue(row), StringComparer.Ordinal),
    };

    /// <summary>The page of <paramref name="rows"/> the request asks. A filter named in <paramref name="taken"/> was already used by the source of the rows; <paramref name="search"/> false: so was the search text.</summary>
    public static (IReadOnlyList<object> Items, int Total) Page(IEnumerable<IDictionary<string, object?>> rows, GridRequest grid, IReadOnlySet<string> taken, bool search = true, IEnumerable<KeyValuePair<string, string?>>? where = null)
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
            if (f.Op == "in")   // SCRUM-1384: as the database lists take it
            {
                var listed = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                query = query.Where(r => Text(r, field) is { } held && listed.Contains(held));
                continue;
            }
            query = f.Op == "eq" ? query.Where(r => string.Equals(Text(r, field), value, StringComparison.OrdinalIgnoreCase)) : query.Where(r => (Text(r, field) ?? "").Contains(value, StringComparison.OrdinalIgnoreCase));
        }
        foreach (var (field, expected) in where ?? []) query = query.Where(r => string.Equals(Text(r, field), expected, StringComparison.OrdinalIgnoreCase));
        var list = query.ToList();
        if (grid.Sort.FirstOrDefault(s => list.Count > 0 && list[0].ContainsKey(s.Field)) is { } sort)
            list = (sort.Descending ? list.OrderByDescending(r => r[sort.Field], Comparer<object?>.Create(Compare)) : list.OrderBy(r => r[sort.Field], Comparer<object?>.Create(Compare))).ToList();
        var page = Math.Max(1, grid.Page);
        return (list.Skip((page - 1) * grid.PageSize).Take(grid.PageSize).Cast<object>().ToList(), list.Count);
    }

    private static string? Text(IDictionary<string, object?> row, string field) => row.TryGetValue(field, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

    private static int Compare(object? a, object? b)
        => a is IComparable ca && b is not null && a.GetType() == b.GetType() ? ca.CompareTo(b) : string.Compare(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.CurrentCultureIgnoreCase);
}
