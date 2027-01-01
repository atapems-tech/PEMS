using System.Globalization;

namespace PEMS.Application.Grids;

// The one request shape of the data grid: page, page size, sort, filters, search. RecordFilter applies it to the rows of a model.

public sealed record GridSort(string Field, bool Descending);

/// <summary>One column filter.</summary>
public sealed record GridFilter(string Field, string Op, string Value);

public sealed record GridRequest(int Page, int PageSize, IReadOnlyList<GridSort> Sort, IReadOnlyList<GridFilter> Filters, string? Search)
{
    public const int MaxPageSize = 500;

    /// <summary>Reads
    /// <c>?page=2&amp;pageSize=50&amp;sort=name,-created&amp;q=pump&amp;f.name=contains:abc&amp;f.age=gte:18&amp;f.status=in:Open,Closed</c>.</summary>
    public static GridRequest FromQuery(IEnumerable<KeyValuePair<string, string?>> query, int defaultPageSize = 50)
    {
        var map = query.GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
        int Int(string key, int fallback) => map.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n
            : fallback;
        var size = Math.Clamp(Int("pageSize", defaultPageSize), 1, MaxPageSize);
        var page = Math.Max(Int("page", 1), 1);
        var sort = new List<GridSort>();
        if (map.TryGetValue("sort", out var s) && !string.IsNullOrWhiteSpace(s))
            foreach (var part in s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(5))
                sort.Add(part.StartsWith('-') ? new GridSort(part[1..], true) : new GridSort(part.TrimStart('+'), false));
        var filters = new List<GridFilter>();
        foreach (var (key, value) in map)
        {
            if (!key.StartsWith("f.", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(value)) continue;
            var field = key[2..];
            var colon = value.IndexOf(':');
            if (colon > 0 && value[..colon] == "opt")   // eq when given, nothing when blank
            {
                if (!string.IsNullOrWhiteSpace(value[(colon + 1)..])) filters.Add(new GridFilter(field, "eq", value[(colon + 1)..].Trim()));
            }
            // any operator when given, nothing when blank ("f.count=opt-gt:{{params.least}}")
            else if (colon > 4 && value.StartsWith("opt-", StringComparison.Ordinal) && IsOperator(value[4..colon]))
            {
                if (!string.IsNullOrWhiteSpace(value[(colon + 1)..])) filters.Add(new GridFilter(field, value[4..colon], value[(colon + 1)..].Trim()));
            }
            else if (colon > 0 && IsOperator(value[..colon]))
                filters.Add(new GridFilter(field, value[..colon], value[(colon + 1)..]));
            else filters.Add(new GridFilter(field, "", value));
            if (filters.Count >= 20) break;
        }
        return new GridRequest(page, size, sort, filters, map.TryGetValue("q", out var q) && !string.IsNullOrWhiteSpace(q) ? q.Trim() : null);
    }

    /// <summary>Whether the word before the colon of a filter is an operator.</summary>
    public static bool IsOperator(string word)
        => word is "eq" or "ne" or "contains" or "startsWith" or "endsWith" or "gt" or "gte" or "lt" or "lte" or "in" or "range";
}

/// <summary>A list that is not read. <c>ForUser</c>: the message is a sentence in the language of the user, which the list shows.</summary>
public sealed class GridQueryException(string message, bool forUser = false) : Exception(message)
{
    public bool ForUser => forUser;
}
