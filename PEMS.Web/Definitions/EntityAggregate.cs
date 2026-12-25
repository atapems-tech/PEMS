using Microsoft.EntityFrameworkCore;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityChecks;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1398: how many rows a table without a model has, as one row: <c>{ "kind": "grid", "provider": "entity-aggregate", "parameters": { "entity": "RolePermission", "measures": [ { "name": "number", "fn": "count" } ],
/// "openCounts": true } }</c>. The reader needs the read right of the table, or the source is one of <see cref="OpenCounts"/>. Every other total is one of a model (<see cref="RecordAggregateProvider"/>).
/// </summary>
public sealed class EntityAggregateProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public string Key => "entity-aggregate";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static async Task<bool> GateAsync(IServiceProvider services, EntityRegistration entity, GridDataRequest request, CancellationToken ct)
        => OpenCounts.On(request.Parameters) || await EntityAccess.CanReadAsync(services, entity, request.Roles, ct);

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        if (catalog.Get(request.Parameters.GetValueOrDefault("entity")) is not { } entity) return true;   // not set up: refused for that, not for the user
        using var scope = ActionScope.Open(scopes);
        return await GateAsync(scope.ServiceProvider, entity, request, ct);
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var entity = catalog.Get(request.Parameters.GetValueOrDefault("entity")) ?? throw new GridQueryException("unknown entity");
        using var scope = ActionScope.Open(scopes);
        if (!await GateAsync(scope.ServiceProvider, entity, request, ct)) throw new UnauthorizedAccessException();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var count = await EntityExpressions.Call<Task<int>>(typeof(EntityAggregateProvider), nameof(CountAsync), [entity.ClrType], db, ct);
        var measures = (JsonNode.Parse(request.Parameters.GetValueOrDefault("measures") ?? "[]") as JsonArray ?? []).OfType<JsonObject>();
        return ([measures.ToDictionary(m => EntityJson.Str(m["name"])!, _ => (object?)count, StringComparer.Ordinal)], 1);
    }

    private static Task<int> CountAsync<T>(PEMSDbContext db, CancellationToken ct) where T : class => db.Set<T>().CountAsync(ct);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (catalog.Get(EntityJson.Str(parameters?["entity"])) is null) return [NoEntity(catalog)];
        var errors = new List<DefinitionFieldError>();
        OpenCounts.Check(parameters, errors);
        if (parameters!["measures"] is not JsonArray { Count: 1 }) errors.Add(Required("/measures", "measures is a list of one count."));
        foreach (var (measure, at) in Objects(parameters["measures"], "/measures", "A measure is an object { name, fn }.", errors))
        {
            if (!IsNamed(measure["name"])) errors.Add(Required($"{at}/name", "A measure needs a name (the column key)."));
            if (EntityJson.Str(measure["fn"]) != "count") errors.Add(new($"{at}/fn", "unknown-function", "Def_Err_Type", "fn is count; the other totals are those of a model."));
        }
        return errors;
    }
}
