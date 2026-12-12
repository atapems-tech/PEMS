using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-1303 (redesign C5, E1-C2): the computed data source. A data source reads the rows of a named query (INamedQuery) by its name:
// { "kind": "grid", "provider": "computed", "parameters": { "query": "shop.top-customers", "args": { "top": 10 }, "filterable": [ "region" ] } }.
// The read permission is the query's own, {name}.read (as m.x.read of a model); a filter the definition does not list in filterable is refused; the grid's sort and paging apply to the rows
// the query returns. A query name is unique: two queries with one name stop the start (ComputedQueryStartCheck).

/// <summary>The pure parts of the computed data source: the index of the queries, the parameters, and the sort and paging of the rows.</summary>
public static class ComputedSources
{
    public const string ProviderKey = "computed";

    /// <summary>The queries by name. Two queries with one name, or a name that is not slugs joined by a dot (module first), are a start problem.</summary>
    public static IReadOnlyDictionary<string, INamedQuery> Index(IEnumerable<INamedQuery> queries)
    {
        var index = new Dictionary<string, INamedQuery>(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var query in queries)
        {
            if (!IsName(query.Name)) problems.Add($"The named query '{query.Name}' ({query.GetType().Name}) is not named module.query (lowercase slugs).");
            else if (!index.TryAdd(query.Name, query)) problems.Add($"Two named queries are named '{query.Name}': {index[query.Name].GetType().Name} and {query.GetType().Name}.");
        }
        if (problems.Count > 0) throw new InvalidOperationException(string.Join(" ", problems));
        return index;
    }

    /// <summary>A query name: two slugs or more joined by dots, the module first.</summary>
    public static bool IsName(string? name) => name is not null && name.Split('.') is { Length: >= 2 } parts && parts.All(Slug.IsValid);

    /// <summary>The read permission of a query: <c>{name}.read</c>.</summary>
    public static string Permission(string name) => name + ".read";

    /// <summary>The definition's <c>args</c>: name to value as text (a string as it is, any other value as JSON).</summary>
    public static IReadOnlyDictionary<string, string?> Args(string? argsJson)
    {
        var args = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(argsJson)) return args;
        JsonObject? root;
        try { root = JsonNode.Parse(argsJson) as JsonObject; }
        catch (JsonException) { return args; }
        foreach (var (name, value) in root ?? []) args[name] = EntityJson.Str(value) ?? value?.ToJsonString();
        return args;
    }

    /// <summary>The names the definition lets a grid filter by (<c>filterable</c>).</summary>
    public static IReadOnlyList<string> Filterable(string? filterableJson)
    {
        if (string.IsNullOrWhiteSpace(filterableJson)) return [];
        try { return EntityJson.Names(JsonNode.Parse(filterableJson)); }
        catch (JsonException) { return []; }
    }

    /// <summary>The grid's filters, each on a name of <paramref name="filterable"/>; another is refused (the grid answers it as an invalid request).</summary>
    public static IReadOnlyList<GridFilter> Filters(GridRequest grid, IReadOnlyList<string> filterable)
    {
        foreach (var f in grid.Filters)
            if (!filterable.Contains(f.Field, StringComparer.Ordinal)) throw new GridQueryException($"'{f.Field}' is not a filter of this data source.");
        return grid.Filters;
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

/// <summary>SCRUM-1303 (C5): the <c>computed</c> grid provider: the rows of a named query (see <see cref="ComputedSources"/>).</summary>
public sealed class ComputedGridProvider(IServiceScopeFactory scopes, IEnumerable<INamedQuery> queries) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    private readonly IReadOnlyDictionary<string, INamedQuery> _queries = ComputedSources.Index(queries);

    public string Key => ComputedSources.ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (EntityJson.Str(parameters?["query"]) is not { } name)
            errors.Add(new("/query", "required", "Def_Err_Required", "query is the name of a registered named query (module.query)."));
        else if (!_queries.ContainsKey(name))
            errors.Add(new("/query", "unknown-query", "Def_Err_Unknown", $"'{name}' is not a registered named query."));
        if (parameters?["args"] is { } args && args is not JsonObject) errors.Add(new("/args", "wrong-type", "Def_Err_Type", "args is an object: name to value."));
        if (parameters?["filterable"] is { } filterable && (filterable is not JsonArray list || list.Any(n => EntityJson.Str(n) is not { Length: > 0 })))
            errors.Add(new("/filterable", "wrong-type", "Def_Err_Type", "filterable is a list of the names a grid may filter by."));
        return errors;
    }

    /// <summary>The gate of the run: the query's read permission <c>{name}.read</c> for these roles (true for an unknown query, which the run refuses for another reason).</summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return await MayAsync(scope.ServiceProvider, request, ct);
    }

    private static async Task<bool> MayAsync(IServiceProvider services, GridDataRequest request, CancellationToken ct)
        => request.Parameters.GetValueOrDefault("query") is not { } name
           || await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(ComputedSources.Permission(name), request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        if (request.Parameters.GetValueOrDefault("query") is not { } name || !_queries.TryGetValue(name, out var query)) throw new GridQueryException("unknown named query");
        if (!await MayAsync(scope.ServiceProvider, request, ct)) throw new UnauthorizedAccessException();
        var filters = ComputedSources.Filters(request.Grid, ComputedSources.Filterable(request.Parameters.GetValueOrDefault("filterable")));
        var call = new NamedQueryCall(ComputedSources.Args(request.Parameters.GetValueOrDefault("args")), filters, request.Grid.Search, request.Roles, request.UserName, request.Culture,
            scope.ServiceProvider);
        var (rows, _) = await query.RunAsync(call, ct);
        return (ComputedSources.Page(rows, request.Grid).Cast<object>().ToList(), rows.Count);
    }
}

/// <summary>SCRUM-1303 (C5): two named queries with one name stop the start, before any data source reads one.</summary>
public sealed class ComputedQueryStartCheck(IEnumerable<INamedQuery> queries) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        ComputedSources.Index(queries);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
