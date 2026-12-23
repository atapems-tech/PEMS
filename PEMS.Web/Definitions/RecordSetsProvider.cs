using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1066: the grid provider <c>record-sets</c>: the rows of one row set (<see cref="RecordSets"/>) as a data source.
/// { "kind": "grid", "provider": "record-sets", "permission": "...", "parameters": { "recordType": "shop.order", "sets": { ... }, "rows": "lines", "columns": [ "id", "total" ] } }.
/// recordType is the model whose read right opens the source; only the listed columns leave the server. A filter or query value of the request is posted.&lt;name&gt; (and param:&lt;name&gt; in a where);
/// a grid filter on a listed column narrows the rows, unless a set reads that name itself.
/// </summary>
public sealed class RecordSetsProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const string ProviderKey = "record-sets";
    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (!RecordSql.IsTypeKey(EntityJson.Str(parameters?["recordType"]))) errors.Add(new("/recordType", "required", "Def_Err_Required", "recordType is the model whose read right opens this source."));
        var known = RecordSets.Check(parameters?["sets"], "/sets", errors);
        if (!known.Contains(EntityJson.Str(parameters?["rows"]) ?? "")) errors.Add(new("/rows", "required", "Def_Err_Required", "rows names the row set the source answers with."));
        if (EntityJson.Names(parameters?["columns"]) is not { Count: > 0 } columns || !columns.All(RecordSets.IsColumn)) errors.Add(new("/columns", "required", "Def_Err_Required", "columns lists the columns that are sent."));
        return errors;
    }

    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (type, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);
        if (type is null || !may || JsonNode.Parse(request.Parameters.GetValueOrDefault("sets") ?? "null") is not JsonObject sets) return ([], 0);
        var db = services.GetRequiredService<PEMSDbContext>();

        var posted = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in request.Query ?? new Dictionary<string, string?>()) posted[name] = value;
        foreach (var filter in request.Grid.Filters) posted[filter.Field] = filter.Value;
        var texts = RecordSets.Texts(sets).ToList();
        var user = await FlowUser.ForAsync(db, request.UserName, request.Roles, texts, ct);
        var run = new RecordSets(services, db, posted, user.Root(), DateTime.Now, await RecordSets.PermissionsAsync(services, sets, request.Roles, ct));
        await run.RunAsync(sets, ct);

        var columns = EntityJson.Names(JsonNode.Parse(request.Parameters.GetValueOrDefault("columns") ?? "[]"));
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rows = run[request.Parameters.GetValueOrDefault("rows") ?? ""]
            .Select(r => (IReadOnlyDictionary<string, object?>)columns.ToDictionary(c => c, c => Sent(r.GetValueOrDefault(c)), StringComparer.Ordinal)).ToList();
        // a value a set reads itself (param:name, posted.name) is an argument, not a column filter
        rows = NamedRows.Narrow(rows, request.Grid.Search, request.Grid.Filters.Where(f => columns.Contains(f.Field) && !texts.Any(t => t.Contains("posted." + f.Field, StringComparison.Ordinal) || t.TrimEnd('?') == "param:" + f.Field)));
        return (ComputedSources.Page(rows, request.Grid).Cast<object>().ToList(), rows.Count);
    }

    private static object? Sent(object? value) => value is System.Collections.IEnumerable and not string ? RecordSets.TextOf(value) : value;
}
