using System.Globalization;

namespace PEMS.Web.Api;

/// <summary>The names a list knows: what it shows, sorts by and filters by. Null: the source of the list says itself what it does not know.</summary>
public sealed record ApiListNames(IReadOnlySet<string>? Fields, IReadOnlySet<string>? Sort, IReadOnlySet<string>? Filters);

/// <summary>The one list query contract: <c>sort</c>, <c>filter[field]</c>, <c>q</c>, <c>fields</c>, offset paging (chapter 08, rules 9 and 10).</summary>
public sealed record ApiListQuery
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 200;
    public const int MaxOffsetRows = 10_000;
    private const string FilterStart = "filter[";

    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = DefaultPageSize;
    public string? Q { get; init; }
    public IReadOnlyList<(string Field, bool Descending)> Sort { get; init; } = Array.Empty<(string, bool)>();
    public IReadOnlyDictionary<string, string> Filters { get; init; } = new Dictionary<string, string>();

    /// <summary>The fields the answer keeps; null = all.</summary>
    public IReadOnlySet<string>? Fields { get; init; }

    /// <summary>Reads the query of a list and refuses every name the list does not know. With errors the query is not to be used.</summary>
    public static ApiListQuery Read(IQueryCollection query, ApiListNames names, out List<ApiFieldError> errors)
    {
        TryParse(query, out var asked, out errors);
        ApiFields.TryParse(query, names.Fields, out var fields, out var unknown);
        errors.AddRange(unknown);
        errors.AddRange(asked.Sort.Where(s => names.Sort?.Contains(s.Field) == false)
            .Select(s => new ApiFieldError("/sort", "unknown-field", "Api_Err_UnknownField", $"Cannot sort by '{s.Field}'.")));
        errors.AddRange(asked.Filters.Keys.Where(f => names.Filters?.Contains(f) == false)
            .Select(f => new ApiFieldError($"/filter/{f}", "unknown-field", "Api_Err_UnknownField", $"Cannot filter by '{f}'.")));
        return asked with { Fields = fields };
    }

    public static bool TryParse(IQueryCollection query, out ApiListQuery result, out List<ApiFieldError> errors)
    {
        errors = new List<ApiFieldError>();
        var page = ReadInt(query, "page", 1, 1, int.MaxValue, errors);
        var size = ReadInt(query, "pageSize", DefaultPageSize, 1, MaxPageSize, errors);
        if (errors.Count == 0 && (long)page * size > MaxOffsetRows)
            errors.Add(new ApiFieldError("/page", "offset-limit", "Api_Err_OffsetLimit",
                $"Offset paging stops at {MaxOffsetRows} rows; use a filter or a cursor export."));

        var sort = new List<(string, bool)>();
        foreach (var part in query["sort"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            sort.Add(part.StartsWith('-') ? (part[1..], true) : (part.TrimStart('+'), false));

        var filters = query.Where(kv => kv.Key.Length > FilterStart.Length + 1 && kv.Key.StartsWith(FilterStart, StringComparison.Ordinal) && kv.Key.EndsWith(']'))
            .GroupBy(kv => kv.Key[FilterStart.Length..^1], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last().Value.ToString(), StringComparer.OrdinalIgnoreCase);

        result = new ApiListQuery { Page = page, PageSize = size, Q = string.IsNullOrWhiteSpace(query["q"]) ? null : query["q"].ToString().Trim(),
            Sort = sort, Filters = filters };
        return errors.Count == 0;
    }

    /// <summary>The filter <paramref name="name"/> as true or false; null when it is not asked or says neither, which is an error.</summary>
    public bool? Flag(string name, List<ApiFieldError> errors)
    {
        if (!Filters.TryGetValue(name, out var asked)) return null;
        if (bool.TryParse(asked, out var flag)) return flag;
        errors.Add(new ApiFieldError("/filter/" + name, "wrong-type", null, "Use true or false."));
        return null;
    }

    private static int ReadInt(IQueryCollection q, string name, int fallback, int min, int max, List<ApiFieldError> errors)
    {
        if (!q.TryGetValue(name, out var raw) || raw.Count == 0 || raw[0]!.Length == 0) return fallback;
        if (!int.TryParse(raw[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < min || n > max)
        {
            errors.Add(new ApiFieldError("/" + name, "out-of-range", "Api_Err_OutOfRange", $"{name} must be between {min} and {max}."));
            return fallback;
        }
        return n;
    }
}

/// <summary>A page of a list response (offset paging has a total).</summary>
public sealed record ApiPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
