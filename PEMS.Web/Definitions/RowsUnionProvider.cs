using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// The rows of several grid data sources as one list (a lookup that finds a thing kept in more than one model). The rows come in the order of the sources.
// distinct: a column; a later row whose value of it (case and outer spaces left out) was already given is left out. limit. A source that could not be
// read is left out and the list says so; one the user may not read is left out in silence.
public sealed class RowsUnionProvider(IServiceScopeFactory scopes) : DefinitionHandler(ProviderKey), IGridDataProvider
{
    public const int MaxSources = 16, MaxPass = 10, DefaultLimit = 50, MaxLimit = 500;
    public const string ProviderKey = "rows-union";

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) { errors.Required("/sources", "sources is required."); return; }
        if (parameters["sources"] is not JsonArray sources || sources.Count is < 1 or > MaxSources || sources.Any(s => !IsSlug(s)))
            errors.WrongType("/sources", $"sources is a list of 1 to {MaxSources} grid data source keys.");
        if (parameters["pass"] is { } pass && (pass is not JsonArray names || names.Count is < 1 or > MaxPass || names.Any(n => !RecordSql.IsName(Str(n)))))
            errors.WrongType("/pass", $"pass is a list of 1 to {MaxPass} request parameter names handed on to every source.");
        if (parameters["require"] is { } require
            && (require is not JsonArray needed || needed.Count is < 1 or > MaxPass || needed.Any(n => !RecordSql.IsName(Str(n)))))
            errors.WrongType("/require", $"require is a list of 1 to {MaxPass} request parameter names that must hold a text.");
        errors.Expect(parameters["min"], n => WholeNumber(n) is >= 1 and <= 20, "/min",
            "min is the least number of characters of a required parameter, 1 to 20.");
        if (parameters["distinct"] is { } distinct && !RecordSql.IsName(Str(distinct))) errors.InvalidName("/distinct", "distinct is a column of the rows.");
        errors.Expect(parameters["limit"], n => WholeNumber(n) is >= 1 and <= MaxLimit, "/limit",
            $"limit is a whole number from 1 to {MaxLimit} ({DefaultLimit} when left out).");
        RowsUnionList.Check(parameters, errors);   // "sort": the whole list, sorted and paged as a grid
    }

    public static IReadOnlyList<string> Names(string? json)
    {
        try { return json is null ? [] : (JsonNode.Parse(json) as JsonArray ?? []).Select(Str).OfType<string>().ToList(); }
        catch (JsonException) { return []; }
    }

    /// <summary>The request parameters handed on: each named one, as it came (plain or as the filter <c>f.name</c>).</summary>
    public static List<KeyValuePair<string, string?>> Passed(IReadOnlyList<string> pass, IReadOnlyDictionary<string, string?>? query)
    {
        var passed = new List<KeyValuePair<string, string?>>();
        foreach (var name in pass)
            foreach (var key in new[] { name, "f." + name })
                if (query is not null && query.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) passed.Add(new(key, value));
        return passed;
    }

    /// <summary>Whether every required parameter (plain or as the filter <c>f.name</c>) holds a text of at least <paramref name="min"/> characters.</summary>
    public static bool Given(IReadOnlyList<string> require, int min, IReadOnlyDictionary<string, string?>? query)
        => require.All(name => new[] { name, "f." + name }.Any(key => query is not null && query.TryGetValue(key, out var value)
            && value?.Trim().Length >= min));

    /// <summary>The rows of the sources in their order, without a later row whose <paramref name="distinct"/> value was already given, at most
    /// <paramref name="limit"/>.</summary>
    public static List<object> Merge(IEnumerable<IReadOnlyList<object>> parts, string? distinct, int limit)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<object>();
        foreach (var part in parts)
            foreach (var row in part)
            {
                if (rows.Count >= limit) return rows;
                if (distinct is not null && row is IReadOnlyDictionary<string, object?> columns && columns.TryGetValue(distinct, out var value)
                    && Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() is { Length: > 0 } text && !seen.Add(text)) continue;
                rows.Add(row);
            }
        return rows;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var limit = int.TryParse(request.Parameters.GetValueOrDefault("limit"), NumberStyles.None, CultureInfo.InvariantCulture, out var cap)
            && cap is >= 1 and <= MaxLimit ? cap : DefaultLimit;
        var min = int.TryParse(request.Parameters.GetValueOrDefault("min"), NumberStyles.None, CultureInfo.InvariantCulture, out var least) && least >= 1
            ? least : 1;
        if (!Given(Names(request.Parameters.GetValueOrDefault("require")), min, request.Query)) return ([], 0);
        var query = Passed(Names(request.Parameters.GetValueOrDefault("pass")), request.Query);
        if (Names(request.Parameters.GetValueOrDefault(RowsUnionList.SortProperty)) is { Count: > 0 } sort) return await WholeAsync(request, query, sort, ct);
        query.Add(new("pageSize", limit.ToString(CultureInfo.InvariantCulture)));
        using var scope = ActionScope.Open(scopes);
        var executor = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
        var parts = new List<IReadOnlyList<object>>();
        foreach (var source in Names(request.Parameters.GetValueOrDefault("sources")).Take(MaxSources))
        {
            var result = await executor.QueryAsync(source, query, request.Culture, request.Roles, request.UserName, "core", ct);
            Tell(request, result);
            if (result.Status == DataStatus.Ok && result.Items is { } items) parts.Add(items);
        }
        var rows = Merge(parts, request.Parameters.GetValueOrDefault("distinct"), limit);
        return (rows, rows.Count);
    }

    /// <summary>Says beside the rows that a source could not be read, or what that source itself tells.</summary>
    public static void Tell(GridDataRequest request, DataResult result)
    {
        if (result.Told is { } told) request.Told.Add(told);
        else if (result.Status is DataStatus.NotFound or DataStatus.Invalid) request.Told.Add(EngineText("grid.partNotRead").Resolve(CultureInfo.GetCultureInfo(request.Culture)));
    }

    private async Task<(IReadOnlyList<object> Items, int Total)> WholeAsync(GridDataRequest request, IReadOnlyList<KeyValuePair<string, string?>> passed,
        IReadOnlyList<string> sort, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var executor = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
        var parts = new List<IReadOnlyList<object>>();
        foreach (var source in Names(request.Parameters.GetValueOrDefault("sources")).Take(MaxSources))
            parts.Add(await RowsUnionList.AllAsync(executor, source, passed, request.Culture, request.Roles, request.UserName, ct,
                result => Tell(request, result)));
        var merged = Merge(parts, request.Parameters.GetValueOrDefault("distinct"), int.MaxValue);
        var rows = RowsUnionList.Where(merged, request.Parameters.GetValueOrDefault(RowsUnionList.WhereProperty), Clock.Now).ToList();
        return RowsUnionList.Page(rows, RowsUnionList.SortOf(sort), Names(request.Parameters.GetValueOrDefault("pass")).ToHashSet(StringComparer.Ordinal),
            request.Grid);
    }
}
