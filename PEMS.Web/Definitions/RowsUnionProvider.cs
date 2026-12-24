using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): the rows of several grid data sources as one list (a lookup that finds a thing kept in more than one model).
//
//   { "kind": "grid", "provider": "rows-union", "parameters": { "sources": ["parts-approved", "parts-stock"], "pass": ["q"], "distinct": "partNumber", "limit": 20 } }
//
// Each source is asked as the signed-in user, with its own permission, gate, row access and filters; a source the user may not read, or one that refuses the request, gives no rows.
// pass: the request parameters handed on to every source (as they came: "q", or the filter "f.q"). The rows come in the order of the sources. distinct: a column; a later row whose
// value of it (case and outer spaces left out) was already given is left out. limit: the most rows of the answer and of each source (50 when left out).
// require: request parameters that must hold a text of at least min characters (1 when left out), else the answer has no row (a search box that reads nothing until something is typed).
public sealed class RowsUnionProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public const int MaxSources = 16, MaxPass = 10, DefaultLimit = 50, MaxLimit = 500;
    public const string ProviderKey = "rows-union";
    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("source:rows-union");

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) { errors.Add(new("/sources", "required", "Def_Err_Required", "sources is required.")); return errors; }
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of rows-union."));
        if (parameters["sources"] is not JsonArray sources || sources.Count is < 1 or > MaxSources || sources.Any(s => !Slug.IsValid(EntityJson.Str(s))))
            errors.Add(new("/sources", "wrong-type", "Def_Err_Type", $"sources is a list of 1 to {MaxSources} grid data source keys."));
        if (parameters["pass"] is { } pass && (pass is not JsonArray names || names.Count is < 1 or > MaxPass || names.Any(n => !RecordSql.IsName(EntityJson.Str(n)))))
            errors.Add(new("/pass", "wrong-type", "Def_Err_Type", $"pass is a list of 1 to {MaxPass} request parameter names handed on to every source."));
        if (parameters["require"] is { } require && (require is not JsonArray needed || needed.Count is < 1 or > MaxPass || needed.Any(n => !RecordSql.IsName(EntityJson.Str(n)))))
            errors.Add(new("/require", "wrong-type", "Def_Err_Type", $"require is a list of 1 to {MaxPass} request parameter names that must hold a text."));
        if (parameters["min"] is { } min && !(min is JsonValue mv && mv.TryGetValue<int>(out var least) && least is >= 1 and <= 20))
            errors.Add(new("/min", "wrong-type", "Def_Err_Type", "min is the least number of characters of a required parameter, 1 to 20."));
        if (parameters["distinct"] is { } distinct && !RecordSql.IsName(EntityJson.Str(distinct))) errors.Add(new("/distinct", "invalid-name", "Def_Err_Key", "distinct is a column of the rows."));
        if (parameters["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var cap) && cap is >= 1 and <= MaxLimit))
            errors.Add(new("/limit", "wrong-type", "Def_Err_Type", $"limit is a whole number from 1 to {MaxLimit} ({DefaultLimit} when left out)."));
        RowsUnionList.Check(parameters, errors);   // SCRUM-1111 (ERP finish B3): "sort": the whole list, sorted and paged as a grid
        return errors;
    }

    /// <summary>The names of a list parameter (it arrives as JSON text).</summary>
    public static IReadOnlyList<string> Names(string? json)
    {
        try { return json is null ? [] : (JsonNode.Parse(json) as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToList(); }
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
        => require.All(name => new[] { name, "f." + name }.Any(key => query is not null && query.TryGetValue(key, out var value) && value?.Trim().Length >= min));

    /// <summary>The rows of the sources in their order, without a later row whose <paramref name="distinct"/> value was already given, at most <paramref name="limit"/>.</summary>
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
        var limit = int.TryParse(request.Parameters.GetValueOrDefault("limit"), NumberStyles.None, CultureInfo.InvariantCulture, out var cap) && cap is >= 1 and <= MaxLimit ? cap : DefaultLimit;
        var min = int.TryParse(request.Parameters.GetValueOrDefault("min"), NumberStyles.None, CultureInfo.InvariantCulture, out var least) && least >= 1 ? least : 1;
        if (!Given(Names(request.Parameters.GetValueOrDefault("require")), min, request.Query)) return ([], 0);
        var query = Passed(Names(request.Parameters.GetValueOrDefault("pass")), request.Query);
        if (Names(request.Parameters.GetValueOrDefault(RowsUnionList.SortProperty)) is { Count: > 0 } sort) return await WholeAsync(request, query, sort, ct);   // SCRUM-1111 (ERP finish B3)
        query.Add(new("pageSize", limit.ToString(CultureInfo.InvariantCulture)));
        using var scope = ActionScope.Open(scopes);
        var executor = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
        var parts = new List<IReadOnlyList<object>>();
        foreach (var source in Names(request.Parameters.GetValueOrDefault("sources")).Take(MaxSources))
        {
            var result = await executor.QueryAsync(source, query, request.Culture, request.Roles, request.UserName, "core", ct);
            if (result.Status == DataStatus.Ok && result.Items is { } items) parts.Add(items);
        }
        var rows = Merge(parts, request.Parameters.GetValueOrDefault("distinct"), limit);
        return (rows, rows.Count);
    }

    /// <summary>SCRUM-1111 (ERP finish B3): the union as a whole list (see <see cref="RowsUnionList"/>).</summary>
    private async Task<(IReadOnlyList<object> Items, int Total)> WholeAsync(GridDataRequest request, IReadOnlyList<KeyValuePair<string, string?>> passed, IReadOnlyList<string> sort, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var executor = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
        var parts = new List<IReadOnlyList<object>>();
        foreach (var source in Names(request.Parameters.GetValueOrDefault("sources")).Take(MaxSources)) parts.Add(await RowsUnionList.AllAsync(executor, source, passed, request.Culture, request.Roles, request.UserName, ct));
        var merged = Merge(parts, request.Parameters.GetValueOrDefault("distinct"), int.MaxValue);
        var rows = RowsUnionList.Where(merged, request.Parameters.GetValueOrDefault(RowsUnionList.WhereProperty), DateTime.Now).ToList();
        return RowsUnionList.Page(rows, RowsUnionList.SortOf(sort), Names(request.Parameters.GetValueOrDefault("pass")).ToHashSet(StringComparer.Ordinal), request.Grid);
    }
}
