using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityChecks;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1398: the rows of a table that can have no model (a view whose key is a text), under the rights of its registration:
/// <c>{ "kind": "grid", "provider": "entity", "parameters": { "entity": "DefinitionGrantSummary", "fields": ["Kind", "RoleCount"], "search": ["Kind"], "sort": ["Kind", "-RoleCount"] } }</c>.
/// Every other table is read by the record sources.
/// </summary>
public sealed class EntityGridProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public string Key => "entity";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static IReadOnlyList<string> Names(GridDataRequest request, string key) => EntityJson.Names(JsonNode.Parse(request.Parameters.GetValueOrDefault(key) ?? "[]"));

    private static async Task<bool> GateAsync(IServiceProvider services, EntityRegistration entity, GridDataRequest request, CancellationToken ct)
        => await EntityAccess.ReadableAsync(services, entity, request.Roles, ct) is { } readable && Names(request, "fields").Concat(Names(request, "search")).All(readable.Contains);

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        if (catalog.Get(request.Parameters.GetValueOrDefault("entity")) is not { } entity) return true;   // not set up: refused for that, not for the user
        using var scope = scopes.CreateScope();
        return await GateAsync(scope.ServiceProvider, entity, request, ct);
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var entity = catalog.Get(request.Parameters.GetValueOrDefault("entity")) ?? throw new GridQueryException("unknown entity");
        using var scope = scopes.CreateScope();
        if (!await GateAsync(scope.ServiceProvider, entity, request, ct)) throw new UnauthorizedAccessException();
        return await Call<Task<(IReadOnlyList<object>, int)>>(typeof(EntityGridProvider), nameof(RowsAsync), [entity.ClrType], scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), entity, request, ct);
    }

    private static async Task<(IReadOnlyList<object> Items, int Total)> RowsAsync<T>(PEMSDbContext db, EntityRegistration entity, GridDataRequest request, CancellationToken ct) where T : class
    {
        var (fields, search) = (Names(request, "fields"), Names(request, "search"));
        var shown = fields.Append(entity.KeyProperty).Distinct().Select(f => typeof(T).GetProperty(f)!).ToList();
        var columns = new GridFields<T>();
        foreach (var property in shown) Add(columns, property, search.Contains(property.Name));
        columns.TieBreak(EntityCatalog.Camel(entity.KeyProperty));
        var sort = Names(request, "sort").Select(s => new GridSort(EntityCatalog.Camel(s.TrimStart('-')), s.StartsWith('-'))).ToList();
        var asked = request.Grid.Sort.Count == 0 ? request.Grid with { Sort = sort } : request.Grid;
        var query = db.Set<T>().AsNoTracking().ApplyGridFilters(asked, columns);
        var total = await query.CountAsync(ct);
        var rows = new List<object>();
        foreach (var row in await query.ApplyGridSort(asked, columns).Paged(asked).ToListAsync(ct))
        {
            var cells = shown.ToDictionary(f => EntityCatalog.Camel(f.Name), f => Cell(f.GetValue(row)));
            cells.TryAdd("id", cells[EntityCatalog.Camel(entity.KeyProperty)]);   // SCRUM-1350: the key under the name a record source gives it
            rows.Add(cells);
        }
        return (rows, total);
    }

    private static object? Cell(object? value) => value switch
    {
        DateTime date => date.ToString("s", CultureInfo.InvariantCulture),
        TimeSpan time => time.ToString("hh\\:mm", CultureInfo.InvariantCulture),
        Enum choice => choice.ToString(),
        _ => value,
    };

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (catalog.Get(EntityJson.Str(parameters?["entity"])) is not { } entity) return [NoEntity(catalog)];
        var errors = new List<DefinitionFieldError>();
        var (fields, search) = (EntityJson.Names(parameters!["fields"]), EntityJson.Names(parameters["search"]));
        if (fields.Count == 0) errors.Add(Required("/fields", "A grid needs the list of fields it exposes."));
        foreach (var f in fields.Concat(search).Distinct().Where(f => !entity.Readable.Contains(f))) errors.Add(NotReadable("/fields", $"'{f}' is not a readable property of {entity.Name}."));
        foreach (var s in search.Where(s => entity.ClrType.GetProperty(s)?.PropertyType != typeof(string)))
            errors.Add(new("/search", "not-text", "Def_Err_Type", $"'{s}' is not a text property; only text properties are searched."));
        foreach (var s in EntityJson.Names(parameters["sort"]).Where(s => !fields.Contains(s.TrimStart('-')))) errors.Add(NotExposed("/sort", $"The default sort '{s}' must be one of the fields."));
        return errors;
    }
}
