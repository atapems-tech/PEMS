using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>One aggregate column: its name in the row, the function (count, sum, avg, min, max), the index of the value it reads (null for count) and, for a
/// filtered measure, the index of the yes/no column that says whether a row counts for it (null = every row of the group).</summary>
public sealed record AggregateMeasure(string Name, string Function, int? ValueIndex, int? FilterIndex = null)
{
    /// <summary>The function of a number the database counted already: it is taken as it is, 0 without a row.</summary>
    public const string Counted = "counted";

    /// <summary>The measure over the one row per group the database answers with; its value is in <paramref name="index"/>. A sum, an average or a bound of one
    /// value is that value.</summary>
    public static AggregateMeasure Grouped(JsonObject node, int index)
        => new(Str(node["name"])!, Str(node["fn"]) is "count" or "countDistinct" ? Counted : Str(node["fn"])!, index);
}

/// <summary>The groups of a total: rows whose first column is the group key and the rest the values, made into one row per group with its measures, then sorted
/// and paged like any grid.</summary>
public static class AggregateGroups
{
    public const int DefaultMost = 50000;
    public const int AbsoluteMost = 200000;
    public const int MostMonths = 480;   // of a bucket without gaps
    public const int MaxMonths = 120;

    /// <summary>More groups than <c>maxRows</c> are refused, never cut: a share, a sort or a total over a part of the groups would be wrong.</summary>
    public static void Refuse(int groups, int most)
    {
        if (groups > most)
            throw new GridQueryException($"The aggregate has more than {most} groups (maxRows): group by a field with fewer values, or filter the rows.");
    }

    private static decimal? Number(object? value) => value is null ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture);

    /// <summary>The measures of one group of rows; a filtered measure only sees the rows whose filter column is true.</summary>
    private static void Measure(Dictionary<string, object?> row, IReadOnlyCollection<object?[]> group, IReadOnlyList<AggregateMeasure> measures)
    {
        foreach (var m in measures)
        {
            IReadOnlyCollection<object?[]> rows = m.FilterIndex is int f ? group.Where(r => r[f] is true).ToList() : group;
            if (m.Function == "count") { row[m.Name] = rows.Count; continue; }
            if (m.Function == AggregateMeasure.Counted) { row[m.Name] = rows.FirstOrDefault()?[m.ValueIndex!.Value] ?? 0; continue; }
            if (m.Function == "countDistinct")
                { row[m.Name] = rows.Select(r => r[m.ValueIndex!.Value]).Where(v => v is not null && v is not DBNull).Select(v => v!.ToString())
                    .Distinct(StringComparer.Ordinal).Count(); continue; }
            var values = rows.Select(r => Number(r[m.ValueIndex!.Value])).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            decimal? value = null;
            if (values.Count > 0)
                value = m.Function switch { "sum" => values.Sum(), "avg" => Math.Round(values.Average(), 6), "min" => values.Min(), "max" => values.Max(),
                    _ => (decimal?)null };
            row[m.Name] = value;
        }
    }

    /// <summary>Groups the rows by their first column and computes the measures; the group column keeps the key under <paramref name="groupName"/>. A group
    /// without a key (null) is one group with an empty key.</summary>
    public static List<Dictionary<string, object?>> Aggregate(IEnumerable<object?[]> rows, string groupName, IReadOnlyList<AggregateMeasure> measures)
    {
        var result = new List<Dictionary<string, object?>>();
        foreach (var group in rows.GroupBy(r => r[0]?.ToString() ?? "", StringComparer.Ordinal))
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [groupName] = group.First()[0] is { } key ? key : "" };
            Measure(row, group.ToList(), measures);
            result.Add(row);
        }
        return result;
    }

    /// <summary>
    /// groups by the month (<c>yyyy-MM</c>) of the date in the first column; rows without a date are left out. With <paramref name="months"/>, only the months
    /// that end with the month of
    /// <paramref name="now"/> are kept, each one present (a month without rows counts 0), oldest first. With <paramref name="empty"/> every month between the
    /// first and the last one with rows is present too, so a chart over time and a running total have no gap.
    /// </summary>
    public static List<Dictionary<string, object?>> Months(IEnumerable<object?[]> rows, string groupName, IReadOnlyList<AggregateMeasure> measures, int? months,
        DateTime now, bool empty = false)
    {
        static string? Month(object? value) => value switch
        {
            DateTime d => d.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            DateTimeOffset d => d.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            _ => null,
        };
        var byMonth = rows.Select(r => (Key: Month(r[0]), Row: r)).Where(p => p.Key is not null).GroupBy(p => p.Key!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Row).ToList(), StringComparer.Ordinal);
        var keys = months is int n
            ? Enumerable.Range(0, n).Select(i => new DateTime(now.Year, now.Month, 1).AddMonths(i - n + 1).ToString("yyyy-MM", CultureInfo.InvariantCulture))
                .ToList()
            : empty && byMonth.Count > 0 ? Between(byMonth.Keys.Min(StringComparer.Ordinal)!, byMonth.Keys.Max(StringComparer.Ordinal)!)
                : byMonth.Keys.Order(StringComparer.Ordinal).ToList();
        return keys.Select(k =>
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [groupName] = k };
            Measure(row, byMonth.GetValueOrDefault(k) ?? [], measures);
            return row;
        }).ToList();
    }

    // the months from the first to the last; dates further apart than a chart can show (a mistyped year) keep only the last ones
    private static List<string> Between(string first, string last)
    {
        static DateTime Day(string month) => DateTime.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var (from, to) = (Day(first), Day(last));
        var count = Math.Min((to.Year - from.Year) * 12 + to.Month - from.Month + 1, MostMonths);
        return Enumerable.Range(0, count).Select(i => to.AddMonths(i - count + 1).ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToList();
    }

    /// <summary>Sorting (by the group or a measure column; the group ascending when nothing is asked) and the page of the standard grid request; the total is
    /// the number of groups.</summary>
    public static (IReadOnlyList<object> Items, int Total) Shape(List<Dictionary<string, object?>> rows, GridRequest grid)
    {
        IEnumerable<Dictionary<string, object?>> ordered = rows;
        IOrderedEnumerable<Dictionary<string, object?>>? sorted = null;
        foreach (var sort in grid.Sort)
        {
            object? Key(Dictionary<string, object?> r) => r.TryGetValue(sort.Field, out var v) ? v : null;
            sorted = sorted is null
                ? (sort.Descending ? rows.OrderByDescending(Key, ValueComparer.Instance) : rows.OrderBy(Key, ValueComparer.Instance))
                : (sort.Descending ? sorted.ThenByDescending(Key, ValueComparer.Instance) : sorted.ThenBy(Key, ValueComparer.Instance));
        }
        if (sorted is not null) ordered = sorted;
        else if (rows.Count > 0) { var first = rows[0].Keys.First(); ordered = rows.OrderBy(r => r[first], ValueComparer.Instance); }
        var page = ordered.Skip((grid.Page - 1) * grid.PageSize).Take(grid.PageSize).Cast<object>().ToList();
        return (page, rows.Count);
    }

    /// <summary>Numbers compare as numbers, everything else as text; null sorts first.</summary>
    private sealed class ValueComparer : IComparer<object?>
    {
        public static readonly ValueComparer Instance = new();
        public int Compare(object? a, object? b)
        {
            if (a is null || b is null) return a is null ? (b is null ? 0 : -1) : 1;
            if (a is IConvertible && b is IConvertible
                && decimal.TryParse(Convert.ToString(a, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var x)
                && decimal.TryParse(Convert.ToString(b, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture,
                    out var y)) return x.CompareTo(y);
            return string.Compare(a.ToString(), b.ToString(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
