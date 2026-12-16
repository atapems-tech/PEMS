using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1303 (redesign C5, E1-C2): the computed data source. A data source reads the rows of a named query (INamedQuery) by its name:
// { "kind": "grid", "provider": "computed", "parameters": { "query": "shop.top-customers", "args": { "top": 10 }, "filterable": [ "region" ] } }.
// The read permission is the query's own, {name}.read (as m.x.read of a model); a filter the definition does not list in filterable is refused; the grid's sort and paging apply to the rows
// the query returns. A query name is unique: two queries with one name stop the start (ComputedQueryStartCheck).
// SCRUM-1321: a query that declares its permission in code (ICodePermission, as an old service operation did) reads with it instead of {name}.read. An argument "param:<name>" takes the value
// of the grid's filter of that name, or of the request's query ("param:<name>?" may be missing): a filter a query takes as its argument is not one of its column filters, and without a value for
// a required one the source has no rows (the old operation grid: "nothing typed yet"). "filterable": ["*"] lets the grid filter by any column, as the operation grid did. The provider
// computed-options gives the choices of a query (value and label columns), and a form may load its values from a query (FormLoad.Query); all three read through ComputedSources.ReadAsync.
// SCRUM-1320 (joined in train 7): with "filterRows": true the grid's other filters and its quick search apply to the rows the query returns (NamedRows.Narrow: equality or contains over their
// text), as the rows of a read operation were filtered, and no filter is refused; the quick search is left to the query when it takes "param:search". A filter or query value is matched to a
// param: name with the case ignored.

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

    /// <summary>SCRUM-1321: the read permission of <paramref name="query"/> for <paramref name="args"/>: the one its code declares (<see cref="ICodePermission"/>), else <c>{name}.read</c>.</summary>
    public static string? Permission(INamedQuery query, IReadOnlyDictionary<string, string?> args)
        => query is ICodePermission declared ? declared.Permission(NamedArgs.Input(args)) : Permission(query.Name);

    /// <summary>SCRUM-1321: whether <paramref name="roles"/> may read <paramref name="query"/> with <paramref name="args"/>: the one check of the grid, the choices and the form load.</summary>
    public static Task<bool> MayReadAsync(IServiceProvider services, INamedQuery query, IReadOnlyDictionary<string, string?> args, IReadOnlyCollection<string> roles, CancellationToken ct)
        => services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(Permission(query, args), roles, ct);

    /// <summary>SCRUM-1321: the prefix of an argument whose value the request gives (a filter of the grid, or a value of the query); <c>param:name?</c> is optional.</summary>
    public const string ParamPrefix = "param:";

    /// <summary>
    /// SCRUM-1321: the arguments with their <c>param:</c> values bound: from the grid filter of that name (<paramref name="filters"/>), else from <paramref name="query"/>. <c>Missing</c> is true when a
    /// required one has no value (the source then has no rows); <c>Taken</c> are the names of the filters bound as arguments, which are no column filters.
    /// </summary>
    public static (IReadOnlyDictionary<string, string?> Args, bool Missing, ISet<string> Taken) Bind(IReadOnlyDictionary<string, string?> args, IReadOnlyList<GridFilter>? filters,
        IReadOnlyDictionary<string, string?>? query)
    {
        var bound = new Dictionary<string, string?>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missing = false;
        foreach (var (name, value) in args)
        {
            if (value is null || !value.StartsWith(ParamPrefix, StringComparison.Ordinal)) { bound[name] = value; continue; }
            var param = value[ParamPrefix.Length..];
            var optional = param.EndsWith('?');
            if (optional) param = param[..^1];
            var filter = filters?.FirstOrDefault(f => string.Equals(f.Field, param, StringComparison.OrdinalIgnoreCase));
            if (filter is not null) taken.Add(param);
            var given = filter?.Value ?? (query?.FirstOrDefault(q => string.Equals(q.Key, param, StringComparison.OrdinalIgnoreCase)) is { Key: not null } hit ? hit.Value : null);
            if (string.IsNullOrWhiteSpace(given)) { given = null; missing |= !optional; }
            bound[name] = given;
        }
        return (bound, missing, taken);
    }

    /// <summary>
    /// SCRUM-1321: the rows of <paramref name="query"/> for a caller: null when the caller may not read it (<see cref="MayReadAsync"/>), no rows when a required <c>param:</c> argument has no value,
    /// else the query's answer. <paramref name="filters"/> are the column filters left after the binding.
    /// </summary>
    public static async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>?> ReadAsync(IServiceProvider services, INamedQuery query, IReadOnlyDictionary<string, string?> args, bool missing,
        IReadOnlyList<GridFilter> filters, string? search, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        if (!await MayReadAsync(services, query, args, roles, ct)) return null;
        if (missing) return [];
        var (rows, _) = await query.RunAsync(new NamedQueryCall(args, filters, search, roles, userName, culture, services), ct);
        return rows;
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

    /// <summary>
    /// The grid's filters, each on a name of <paramref name="filterable"/>; another is refused (the grid answers it as an invalid request). SCRUM-1321: <c>*</c> in <paramref name="filterable"/> allows
    /// any name; the filters in <paramref name="taken"/> are arguments of the query, not column filters, and are left out.
    /// </summary>
    public static IReadOnlyList<GridFilter> Filters(GridRequest grid, IReadOnlyList<string> filterable, ISet<string>? taken = null)
    {
        var any = filterable.Contains(AnyFilter, StringComparer.Ordinal);
        var kept = grid.Filters.Where(f => taken is null || !taken.Contains(f.Field)).ToList();
        foreach (var f in kept)
            if (!any && !filterable.Contains(f.Field, StringComparer.Ordinal)) throw new GridQueryException($"'{f.Field}' is not a filter of this data source.");
        return kept;
    }

    /// <summary>SCRUM-1321: the entry of <c>filterable</c> that allows a filter on any column.</summary>
    public const string AnyFilter = "*";

    /// <summary>SCRUM-1320: <c>filterRows</c> of the definition (true or "true"): the provider filters the rows the query returns.</summary>
    public static bool FilterRows(string? value) => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>SCRUM-1320: whether the definition's <c>args</c> give the query the quick search (<c>param:search</c>), so the provider does not search its rows again.</summary>
    public static bool TakesSearch(IReadOnlyDictionary<string, string?> args)
        => args.Values.Any(v => v is not null && v.StartsWith(ParamPrefix, StringComparison.Ordinal) && string.Equals(v[ParamPrefix.Length..].TrimEnd('?'), "search", StringComparison.OrdinalIgnoreCase));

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

    /// <summary>
    /// The gate of the run: the query's read permission (<c>{name}.read</c>, or the one its code declares, SCRUM-1321) for these roles (true for an unknown query, which the run refuses for another
    /// reason).
    /// </summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return await MayAsync(scope.ServiceProvider, request, ct);
    }

    private async Task<bool> MayAsync(IServiceProvider services, GridDataRequest request, CancellationToken ct)
        => request.Parameters.GetValueOrDefault("query") is not { } name || !_queries.TryGetValue(name, out var query)
           || await ComputedSources.MayReadAsync(services, query, Bound(request).Args, request.Roles, ct);

    private static (IReadOnlyDictionary<string, string?> Args, bool Missing, ISet<string> Taken) Bound(GridDataRequest request)
        => ComputedSources.Bind(ComputedSources.Args(request.Parameters.GetValueOrDefault("args")), request.Grid.Filters, request.Query);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        if (request.Parameters.GetValueOrDefault("query") is not { } name || !_queries.TryGetValue(name, out var query)) throw new GridQueryException("unknown named query");
        var (args, missing, taken) = Bound(request);
        var filterable = ComputedSources.Filterable(request.Parameters.GetValueOrDefault("filterable"));
        var filterRows = ComputedSources.FilterRows(request.Parameters.GetValueOrDefault("filterRows"));
        var rest = request.Grid.Filters.Where(f => !taken.Contains(f.Field)).ToList();   // SCRUM-1320: with filterRows no filter is refused; the provider applies them to the rows
        var filters = filterRows
            ? rest.Where(f => filterable.Contains(f.Field, StringComparer.Ordinal) || filterable.Contains(ComputedSources.AnyFilter, StringComparer.Ordinal)).ToList()
            : ComputedSources.Filters(request.Grid, filterable, taken);
        var rows = await ComputedSources.ReadAsync(scope.ServiceProvider, query, args, missing, filters, request.Grid.Search, request.Roles, request.UserName, request.Culture, ct)
                   ?? throw new UnauthorizedAccessException();
        if (filterRows) rows = NamedRows.Narrow(rows, ComputedSources.TakesSearch(ComputedSources.Args(request.Parameters.GetValueOrDefault("args"))) ? null : request.Grid.Search, rest);
        return (ComputedSources.Page(rows, request.Grid).Cast<object>().ToList(), rows.Count);
    }
}

/// <summary>
/// SCRUM-1321: the <c>computed-options</c> provider: the choices of a named query, <c>{ "provider": "computed-options", "parameters": { "query", "args", "value", "label" } }</c>, each row a choice
/// (the column <c>value</c>, default <c>value</c>, and the column <c>label</c>, default the value), as operation-options gave them. The query's permission decides (<see cref="ComputedSources.ReadAsync"/>);
/// <c>param:</c> arguments come from the request's query (the field's optionsArgs).
/// </summary>
public sealed class ComputedOptionsProvider(IServiceScopeFactory scopes, IEnumerable<INamedQuery> queries) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    public const string ProviderKey = "computed-options";
    private readonly IReadOnlyDictionary<string, INamedQuery> _queries = ComputedSources.Index(queries);

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (EntityJson.Str(parameters?["query"]) is not { } name)
            errors.Add(new("/query", "required", "Def_Err_Required", "query is the name of a registered named query (module.query)."));
        else if (!_queries.ContainsKey(name))
            errors.Add(new("/query", "unknown-query", "Def_Err_Unknown", $"'{name}' is not a registered named query."));
        if (parameters?["args"] is { } args && args is not JsonObject) errors.Add(new("/args", "wrong-type", "Def_Err_Type", "args is an object: name to value."));
        foreach (var column in new[] { "value", "label" })
            if (parameters?[column] is { } node && EntityJson.Str(node) is not { Length: > 0 }) errors.Add(new("/" + column, "wrong-type", "Def_Err_Type", $"{column} is the name of a column of the query."));
        return errors;
    }

    private static (IReadOnlyDictionary<string, string?> Args, bool Missing, ISet<string> Taken) Bound(DataSourceRequest request)
        => ComputedSources.Bind(ComputedSources.Args(request.Parameters.GetValueOrDefault("args")), null, request.Query);

    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (request.Parameters.GetValueOrDefault("query") is not { } name || !_queries.TryGetValue(name, out var query)) return true;
        using var scope = ActionScope.Open(scopes);
        return await ComputedSources.MayReadAsync(scope.ServiceProvider, query, Bound(request).Args, request.Roles, ct);
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (request.Parameters.GetValueOrDefault("query") is not { } name || !_queries.TryGetValue(name, out var query)) return [];
        using var scope = ActionScope.Open(scopes);
        var (args, missing, _) = Bound(request);
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rows;
        try { rows = await ComputedSources.ReadAsync(scope.ServiceProvider, query, args, missing, [], null, request.Roles, request.UserName, request.Culture, ct) ?? []; }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException) { return []; }   // SCRUM-1320: a business refusal of a read gives no choices, as operation-options

        var value = request.Parameters.GetValueOrDefault("value") ?? "value";
        var label = request.Parameters.GetValueOrDefault("label") ?? value;
        string Show(IReadOnlyDictionary<string, object?> r, string column) => r.TryGetValue(column, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";
        return rows.Select(r => new FieldOption { Value = Show(r, value), Label = TranslatableText.Literal(Show(r, label)) }).ToList();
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
