using System.Globalization;

namespace PEMS.Web.Api;

/// <summary>The names a list knows: what it shows, sorts by and filters by. Null: the source of the list says itself what it does not know.
/// <paramref name="ByCursor"/>: its rows have an id, and the list can go on after one of them.</summary>
public sealed record ApiListNames(IReadOnlySet<string>? Fields, IReadOnlySet<string>? Sort, IReadOnlySet<string>? Filters, bool ByCursor = false);

/// <summary>The one list query contract: <c>sort</c>, <c>filter[field]</c>, <c>q</c>, <c>fields</c>, and the paging: <c>page</c> with <c>pageSize</c>, or
/// <c>limit</c> with <c>cursor</c> (chapter 08, rules 9 and 10).</summary>
public sealed record ApiListQuery
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 200;
    public const int MaxOffsetRows = 10_000;
    private const string FilterStart = "filter[", Id = "id", Cursor = "cursor", Limit = "limit";

    /// <summary>What the API document says of the cursor.</summary>
    public const string CursorText = "With limit in place of page and pageSize the list goes by id (sort=id or -id) without a total: the answer has next, "
        + "which the next request gives as cursor, until it is null.";

    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = DefaultPageSize;
    public string? Q { get; init; }
    public IReadOnlyList<(string Field, bool Descending)> Sort { get; init; } = Array.Empty<(string, bool)>();
    public IReadOnlyDictionary<string, string> Filters { get; init; } = new Dictionary<string, string>();

    /// <summary>The fields the answer keeps; null = all.</summary>
    public IReadOnlySet<string>? Fields { get; init; }

    /// <summary>The list goes by the id of its rows, without a total: <see cref="Sort"/> is the id and <see cref="PageSize"/> the limit.</summary>
    public bool ByCursor { get; init; }

    /// <summary>The id after which the list goes on; null = from its start.</summary>
    public int? AfterId { get; init; }

    /// <summary>Reads the query of a list and refuses every name the list does not know. With errors the query is not to be used.</summary>
    public static ApiListQuery Read(IQueryCollection query, ApiListNames names, out List<ApiFieldError> errors)
    {
        TryParse(query, out var asked, out errors);
        ApiFields.TryParse(query, names.Fields, out var fields, out var unknown);
        errors.AddRange(unknown);
        if (asked.ByCursor && !names.ByCursor)
            errors.Add(new ApiFieldError("/" + Limit, "no-cursor", "Api_Err_NoCursor", "This list has no cursor; use page and pageSize."));
        errors.AddRange(asked.Sort.Where(s => !asked.ByCursor && names.Sort?.Contains(s.Field) == false)
            .Select(s => new ApiFieldError("/sort", "unknown-field", "Api_Err_UnknownField", $"Cannot sort by '{s.Field}'.")));
        errors.AddRange(asked.Filters.Keys.Where(f => names.Filters?.Contains(f) == false)
            .Select(f => new ApiFieldError($"/filter/{f}", "unknown-field", "Api_Err_UnknownField", $"Cannot filter by '{f}'.")));
        return asked with { Fields = fields };
    }

    public static bool TryParse(IQueryCollection query, out ApiListQuery result, out List<ApiFieldError> errors)
    {
        errors = new List<ApiFieldError>();
        var byCursor = query.ContainsKey(Cursor) || query.ContainsKey(Limit);
        var page = ReadInt(query, "page", 1, 1, int.MaxValue, errors);
        var size = ReadInt(query, byCursor ? Limit : "pageSize", DefaultPageSize, 1, MaxPageSize, errors);
        if (errors.Count == 0 && (long)page * size > MaxOffsetRows)
            errors.Add(new ApiFieldError("/page", "offset-limit", "Api_Err_OffsetLimit", $"Offset paging stops at {MaxOffsetRows} rows; use limit and cursor."));

        var sort = new List<(string, bool)>();
        foreach (var part in query["sort"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            sort.Add(part.StartsWith('-') ? (part[1..], true) : (part.TrimStart('+'), false));

        var filters = query.Where(kv => kv.Key.Length > FilterStart.Length + 1 && kv.Key.StartsWith(FilterStart, StringComparison.Ordinal) && kv.Key.EndsWith(']'))
            .GroupBy(kv => kv.Key[FilterStart.Length..^1], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last().Value.ToString(), StringComparer.OrdinalIgnoreCase);

        result = new ApiListQuery { Page = page, PageSize = size, Q = string.IsNullOrWhiteSpace(query["q"]) ? null : query["q"].ToString().Trim(),
            Sort = sort, Filters = filters };
        if (byCursor) result = result.After(query, errors);
        return errors.Count == 0;
    }

    /// <summary>The query as one by cursor; the cursor keeps the direction, so <c>sort</c> need not be repeated with it.</summary>
    private ApiListQuery After(IQueryCollection query, List<ApiFieldError> errors)
    {
        void Refuse(string pointer, string code, string message) => errors.Add(new ApiFieldError("/" + pointer, code, "Api_Err_Cursor", message));
        var text = query[Cursor].ToString();
        var after = text.Length > 0 ? ApiCursor.Read(text) : null;
        if (text.Length > 0 && after is null) Refuse(Cursor, "invalid-cursor", "Use the next of the last answer as it is.");
        if (query.ContainsKey("page") || query.ContainsKey("pageSize")) Refuse("page", "page-and-cursor", "Use page and pageSize, or limit and cursor.");
        if (Filters.ContainsKey(Id)) Refuse("filter/" + Id, "id-and-cursor", "A list by cursor goes by the id; do not filter by it.");
        var descending = after?.Descending ?? (Sort.Count > 0 && Sort[0].Descending);
        if (Sort.Count > 0 && !Sort.SequenceEqual([(Id, descending)]))
            Refuse("sort", "sort-and-cursor", "A list by cursor is sorted by id or -id, the same in every request.");
        return this with { ByCursor = true, AfterId = after?.Id, Page = 1, Sort = [(Id, descending)] };
    }

    /// <summary>The answer of the list. <paramref name="found"/>: the rows that match, by cursor only those after it; <paramref name="last"/>: the id of the last
    /// of <paramref name="items"/>.</summary>
    public object Answer(IReadOnlyList<object> items, int found, Func<int> last)
        => !ByCursor ? new ApiPage<object>(items, Page, PageSize, found)
            : new ApiCursorPage<object>(items, PageSize, items.Count > 0 && found > items.Count ? new ApiCursor(last(), Sort[0].Descending).ToString() : null);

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

/// <summary>The rows after a cursor; <paramref name="Next"/> is null at the end of the list.</summary>
public sealed record ApiCursorPage<T>(IReadOnlyList<T> Items, int Limit, string? Next);
