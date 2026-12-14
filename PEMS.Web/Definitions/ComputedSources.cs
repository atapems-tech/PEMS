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
// SCRUM-1320: a query may name the permission and roles that read it (INamedQuery.Permission, Roles: the floor a read operation set, kept when it moves); an argument "param:x" takes the
// value of the grid's filter x (or the query value x of a choices source), as a read operation's argument did, and that filter is the query's, not a filter of the rows; with
// "filterRows": true the other grid filters and the quick search apply to the rows the query returns (equality or contains over their text), as the rows of a read operation were
// filtered; without it a filter the definition does not list in filterable is refused, as before. The provider "computed-options" gives the rows of a query as choices (value, label).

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

    /// <summary>SCRUM-1320: the permission that reads <paramref name="query"/>: the one it names, else <c>{name}.read</c>; an empty text is none (any signed-in user).</summary>
    public static string PermissionOf(INamedQuery query) => query.Permission ?? Permission(query.Name);

    /// <summary>SCRUM-1320: whether <paramref name="roles"/> may read <paramref name="query"/>: its permission, and one of its roles when it names any. The gate and the run ask this one method.</summary>
    public static async Task<bool> MayRunAsync(IServiceProvider services, INamedQuery query, IReadOnlyCollection<string> roles, CancellationToken ct)
        => await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(PermissionOf(query), roles, ct)
           && (query.Roles is not { Count: > 0 } only || roles.Any(r => only.Contains(r, StringComparer.OrdinalIgnoreCase)));

    /// <summary>SCRUM-1320: the names after <c>param:</c> in the definition's <c>args</c> (the grid filters the query takes as its arguments).</summary>
    public static IReadOnlySet<string> ParamNames(string? argsJson)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(argsJson)) return names;
        JsonObject? root;
        try { root = JsonNode.Parse(argsJson) as JsonObject; }
        catch (JsonException) { return names; }
        foreach (var (_, value) in root ?? []) if (EntityJson.Str(value) is { Length: > 6 } text && text.StartsWith("param:", StringComparison.Ordinal)) names.Add(text[6..]);
        return names;
    }

    /// <summary>
    /// SCRUM-1320: the definition's <c>args</c> with each <c>param:x</c> replaced by the value of the grid filter x, else of the query value x, else null (as a read operation's argument).
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Args(string? argsJson, IReadOnlyList<GridFilter> filters, IReadOnlyDictionary<string, string?>? query)
    {
        var args = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, value) in Args(argsJson))
        {
            if (value is not { Length: > 6 } text || !text.StartsWith("param:", StringComparison.Ordinal)) { args[name] = value; continue; }
            var param = text[6..];
            args[name] = filters.FirstOrDefault(f => string.Equals(f.Field, param, StringComparison.OrdinalIgnoreCase))?.Value
                         ?? (query is not null && query.FirstOrDefault(q => string.Equals(q.Key, param, StringComparison.OrdinalIgnoreCase)) is { Key: not null } hit ? hit.Value : null);
        }
        return args;
    }

    /// <summary>SCRUM-1320: <c>filterRows</c> of the definition (true or "true").</summary>
    public static bool FilterRows(string? value) => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// SCRUM-1320: the rows kept by the grid's other filters (eq: the text equal, ignoring case; any other: the text contains the value) and by the quick search (a text value contains it; skipped
    /// when the query takes the search itself, <c>param:search</c>), as the rows of a read operation were filtered.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> FilterRows(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, IEnumerable<GridFilter> filters, string? search, bool searchTaken)
    {
        static string? Text(IReadOnlyDictionary<string, object?> row, string field) => row.TryGetValue(field, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        IEnumerable<IReadOnlyDictionary<string, object?>> kept = rows;
        if (!searchTaken && !string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            kept = kept.Where(r => r.Values.Any(v => v is string s && s.Contains(q, StringComparison.OrdinalIgnoreCase)));
        }
        foreach (var f in filters)
        {
            var (field, value) = (f.Field, f.Value);
            kept = f.Op == "eq" ? kept.Where(r => string.Equals(Text(r, field), value, StringComparison.OrdinalIgnoreCase)) : kept.Where(r => (Text(r, field) ?? "").Contains(value, StringComparison.OrdinalIgnoreCase));
        }
        return kept.ToList();
    }

    /// <summary>
    /// SCRUM-1320: the rows of an answer object, as a read operation gave them: one row per item of a list (its properties of simple types, the first letter lower-case), a text or a number as a
    /// row with a "value" column, and one object as one row. A named query that moved from a read operation answers its rows with this.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows(object? answer)
    {
        if (answer is null) return [];
        IEnumerable<object?> items = answer is string or IReadOnlyDictionary<string, object?> ? [answer] : answer is System.Collections.IEnumerable e ? e.Cast<object?>() : [answer];
        return items.Select(Row).ToList();
    }

    private static IReadOnlyDictionary<string, object?> Row(object? item)
    {
        if (item is null or string || item.GetType().IsPrimitive || item is decimal) return new Dictionary<string, object?> { ["value"] = item };
        if (item is IReadOnlyDictionary<string, object?> ready) return ready;
        static bool Show(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            return t == typeof(string) || t.IsPrimitive || t == typeof(decimal) || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(TimeSpan) || t.IsEnum;
        }
        return item.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0 && Show(p.PropertyType))
            .ToDictionary(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..], p => p.GetValue(item), StringComparer.Ordinal);
    }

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
    public static IReadOnlyList<GridFilter> Filters(GridRequest grid, IReadOnlyList<string> filterable) => Filters(grid.Filters, filterable);

    /// <summary>SCRUM-1320: <see cref="Filters(GridRequest, IReadOnlyList{string})"/> over a list of filters (those the query does not take as arguments).</summary>
    public static IReadOnlyList<GridFilter> Filters(IReadOnlyList<GridFilter> filters, IReadOnlyList<string> filterable)
    {
        foreach (var f in filters)
            if (!filterable.Contains(f.Field, StringComparer.Ordinal)) throw new GridQueryException($"'{f.Field}' is not a filter of this data source.");
        return filters;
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
        if (parameters?["filterRows"] is { } rowsNode && !(rowsNode is JsonValue rv && rv.TryGetValue<bool>(out _)))   // SCRUM-1320
            errors.Add(new("/filterRows", "wrong-type", "Def_Err_Type", "filterRows is true or false."));
        return errors;
    }

    /// <summary>The gate of the run: the query's read permission (its own, else <c>{name}.read</c>) and roles for these roles (true for an unknown query, which the run refuses for another reason).</summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return await MayAsync(scope.ServiceProvider, request, ct);
    }

    private async Task<bool> MayAsync(IServiceProvider services, GridDataRequest request, CancellationToken ct)
        => request.Parameters.GetValueOrDefault("query") is not { } name || !_queries.TryGetValue(name, out var query)
           || await ComputedSources.MayRunAsync(services, query, request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        if (request.Parameters.GetValueOrDefault("query") is not { } name || !_queries.TryGetValue(name, out var query)) throw new GridQueryException("unknown named query");
        if (!await ComputedSources.MayRunAsync(scope.ServiceProvider, query, request.Roles, ct)) throw new UnauthorizedAccessException();
        var argsJson = request.Parameters.GetValueOrDefault("args");
        var taken = ComputedSources.ParamNames(argsJson);   // SCRUM-1320: the filters the query takes as its arguments
        var rest = request.Grid.Filters.Where(f => !taken.Contains(f.Field)).ToList();
        var filterable = ComputedSources.Filterable(request.Parameters.GetValueOrDefault("filterable"));
        var filterRows = ComputedSources.FilterRows(request.Parameters.GetValueOrDefault("filterRows"));
        var filters = filterRows ? rest.Where(f => filterable.Contains(f.Field, StringComparer.Ordinal)).ToList() : ComputedSources.Filters(rest, filterable);
        var call = new NamedQueryCall(ComputedSources.Args(argsJson, request.Grid.Filters, request.Query), filters, request.Grid.Search, request.Roles, request.UserName, request.Culture,
            scope.ServiceProvider);
        var (rows, _) = await query.RunAsync(call, ct);
        if (filterRows) rows = ComputedSources.FilterRows(rows, rest, request.Grid.Search, taken.Contains("search"));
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
