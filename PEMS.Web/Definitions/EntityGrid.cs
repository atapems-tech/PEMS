using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityChecks;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1398: the rows of a table that has no model (the platform's own: roles, grants, logs, storage), under the rights of its registration:
/// <c>{ "kind": "grid", "provider": "entity", "parameters": { "entity": "StorageRoute", "fields": ["Module", "Priority"], "search": ["Module"], "sort": ["Module", "-Priority"],
/// "lookups": [{ "name": "provider", "entity": "StorageProvider", "foreignKey": "StorageProviderId", "label": "Name" }], "counts": [{ "name": "users", "entity": "IdentityUserRole", "foreignKey": "RoleId" }] } }</c>.
/// A lookup shows a property of the row a key points to; a count the number of related rows, with equal values in <c>where</c> and another field of the row in <c>parentKey</c>. Both are empty for a reader
/// who may not read the related table. A table with a model is read by the record sources.
/// </summary>
public sealed class EntityGridProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public string Key => "entity";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>The rows of one page and who reads them.</summary>
    private sealed record Page(IServiceProvider Services, PEMSDbContext Db, GridDataRequest Request, List<Dictionary<string, object?>> Rows, CancellationToken Ct)
    {
        /// <summary>Whether the reader may read these properties of a related table.</summary>
        public async Task<bool> MayReadAsync(EntityRegistration related, IEnumerable<string> names)
            => await EntityAccess.ReadableAsync(Services, related, Request.Roles, Ct) is { } readable && names.All(readable.Contains);

        public void Set(string column, Func<Dictionary<string, object?>, object?> value)
        {
            foreach (var row in Rows) row[column] = value(row);
        }
    }

    private static IEnumerable<JsonObject> Entries(IReadOnlyDictionary<string, string?> parameters, string key) => ListOf(parameters, key).OfType<JsonObject>();
    private static IReadOnlyList<string> Names(IReadOnlyDictionary<string, string?> parameters, string key) => EntityJson.Names(ListOf(parameters, key));
    private static JsonArray ListOf(IReadOnlyDictionary<string, string?> parameters, string key) => JsonNode.Parse(parameters.GetValueOrDefault(key) ?? "[]") as JsonArray ?? [];

    private static async Task<bool> GateAsync(IServiceProvider services, EntityRegistration entity, GridDataRequest request, CancellationToken ct)
        => await EntityAccess.ReadableAsync(services, entity, request.Roles, ct) is { } readable && Names(request.Parameters, "fields").Concat(Names(request.Parameters, "search")).All(readable.Contains);

    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
    {
        if (catalog.Get(request.Parameters.GetValueOrDefault("entity")) is not { } entity) return true;   // not set up: refused for that, not for the user
        using var scope = scopes.CreateScope();
        return await GateAsync(scope.ServiceProvider, entity, request, ct);
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var p = request.Parameters;
        var entity = catalog.Get(p.GetValueOrDefault("entity")) ?? throw new GridQueryException("unknown entity");
        using var scope = scopes.CreateScope();
        if (!await GateAsync(scope.ServiceProvider, entity, request, ct)) throw new UnauthorizedAccessException();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var sort = Names(p, "sort").Select(s => new GridSort(EntityCatalog.Camel(s.TrimStart('-')), s.StartsWith('-'))).ToList();
        var asked = request.Grid.Sort.Count == 0 ? request.Grid with { Sort = sort } : request.Grid;
        var (rows, total) = await Call<Task<(List<Dictionary<string, object?>>, int)>>(typeof(EntityGridProvider), nameof(RowsAsync), [entity.ClrType], db, entity, Names(p, "fields"), Names(p, "search"), asked, ct);
        var page = new Page(scope.ServiceProvider, db, request, rows, ct);
        if (rows.Count > 0)
        {
            foreach (var count in Entries(p, "counts")) await CountAsync(page, entity, count);
            foreach (var lookup in Entries(p, "lookups")) await LookUpAsync(page, lookup);
        }
        return (rows.Cast<object>().ToList(), total);
    }

    private static async Task<(List<Dictionary<string, object?>> Rows, int Total)> RowsAsync<T>(PEMSDbContext db, EntityRegistration entity, IReadOnlyList<string> fields, IReadOnlyList<string> search,
        GridRequest request, CancellationToken ct) where T : class
    {
        var shown = fields.Append(entity.KeyProperty).Distinct().Select(f => typeof(T).GetProperty(f)!).ToList();
        var columns = new GridFields<T>();
        foreach (var property in shown) Add(columns, property, search.Contains(property.Name));
        columns.TieBreak(EntityCatalog.Camel(entity.KeyProperty));
        var query = db.Set<T>().AsNoTracking().ApplyGridFilters(request, columns);
        var total = await query.CountAsync(ct);
        var rows = new List<Dictionary<string, object?>>();
        foreach (var row in await query.ApplyGridSort(request, columns).Paged(request).ToListAsync(ct))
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

    // ------------------------------------------------------------------ the columns read for the rows of one page, one query each

    private async Task CountAsync(Page page, EntityRegistration entity, JsonObject count)
    {
        var related = catalog.Get(EntityJson.Str(count["entity"]))!;
        var (column, foreignKey) = (EntityJson.Str(count["name"])!, EntityJson.Str(count["foreignKey"])!);
        var parentKey = EntityCatalog.Camel(EntityJson.Str(count["parentKey"]) ?? entity.KeyProperty);
        var where = count["where"] as JsonObject ?? [];
        var may = await page.MayReadAsync(related, where.Select(w => w.Key).Append(foreignKey));
        var keys = page.Rows.Select(r => r[parentKey]).OfType<object>().Distinct().ToList();
        var counts = may ? await Call<Task<Dictionary<string, int>>>(typeof(EntityGridProvider), nameof(CountsAsync), [related.ClrType], page.Db, foreignKey, keys, where, page.Ct) : null;
        page.Set(column, row => counts?.GetValueOrDefault(EntityJson.Show(row[parentKey])));
    }

    private static async Task<Dictionary<string, int>> CountsAsync<T>(PEMSDbContext db, string foreignKey, List<object> keys, JsonObject where, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var condition = And(AllSame(x, where), In(x, typeof(T).GetProperty(foreignKey)!, keys));
        return (await db.Set<T>().AsNoTracking().Where(Where<T>(condition, x)).Select(Value<T>(foreignKey)).ToListAsync(ct)).GroupBy(v => EntityJson.Show(v)).ToDictionary(g => g.Key, g => g.Count());
    }

    private async Task LookUpAsync(Page page, JsonObject lookup)
    {
        var target = catalog.Get(EntityJson.Str(lookup["entity"]))!;
        var (column, label, key) = (EntityJson.Str(lookup["name"])!, EntityJson.Str(lookup["label"])!, EntityCatalog.Camel(EntityJson.Str(lookup["foreignKey"])!));
        var may = await page.MayReadAsync(target, [label]);
        var keys = page.Rows.Select(r => r.GetValueOrDefault(key)).OfType<object>().Distinct().ToList();
        var labels = may ? await Call<Task<Dictionary<string, string>>>(typeof(EntityGridProvider), nameof(LabelsAsync), [target.ClrType], page.Db, target.KeyProperty, label, keys, page.Ct) : null;
        page.Set(column, row => labels?.GetValueOrDefault(EntityJson.Show(row.GetValueOrDefault(key))));
    }

    private static async Task<Dictionary<string, string>> LabelsAsync<T>(PEMSDbContext db, string keyProperty, string label, List<object> keys, CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var (key, text) = (typeof(T).GetProperty(keyProperty)!, typeof(T).GetProperty(label)!);
        return (await db.Set<T>().AsNoTracking().Where(Where<T>(In(x, key, keys), x)).ToListAsync(ct)).ToDictionary(r => EntityJson.Show(key.GetValue(r)), r => EntityJson.Show(text.GetValue(r)));
    }

    // ------------------------------------------------------------------ the check when the definition is loaded

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (catalog.Get(EntityJson.Str(parameters?["entity"])) is not { } entity) return [NoEntity(catalog)];
        var p = parameters!;
        var errors = new List<DefinitionFieldError>();
        var (fields, search) = (EntityJson.Names(p["fields"]), EntityJson.Names(p["search"]));
        if (fields.Count == 0) errors.Add(Required("/fields", "A grid needs the list of fields it exposes."));
        foreach (var f in fields.Concat(search).Distinct().Where(f => !entity.Readable.Contains(f))) errors.Add(NotReadable("/fields", $"'{f}' is not a readable property of {entity.Name}."));
        foreach (var s in search.Where(s => entity.ClrType.GetProperty(s)?.PropertyType != typeof(string)))
            errors.Add(new("/search", "not-text", "Def_Err_Type", $"'{s}' is not a text property; only text properties are searched."));
        foreach (var s in EntityJson.Names(p["sort"]).Where(s => !fields.Contains(s.TrimStart('-')))) errors.Add(NotExposed("/sort", $"The default sort '{s}' must be one of the fields."));
        foreach (var (count, at) in Objects(p["counts"], "/counts", "A count is an object.", errors)) CheckCount(count, at, fields, errors);
        foreach (var (lookup, at) in Objects(p["lookups"], "/lookups", "A lookup is an object.", errors)) CheckLookup(lookup, at, entity, fields, errors);
        return errors;
    }

    private void CheckCount(JsonObject count, string at, IReadOnlyList<string> fields, List<DefinitionFieldError> errors)
    {
        if (!IsNamed(count["name"])) errors.Add(Required($"{at}/name", "A count needs a name (the column key)."));
        if (count["parentKey"] is { } parentKey && !fields.Contains(EntityJson.Str(parentKey) ?? "")) errors.Add(NotReadable($"{at}/parentKey", "The parent key is one of the fields of this data source."));
        if (catalog.Get(EntityJson.Str(count["entity"])) is not { } related) { errors.Add(UnknownEntity($"{at}/entity", "The related entity is not registered.")); return; }
        if (!related.Readable.Contains(EntityJson.Str(count["foreignKey"]) ?? "")) errors.Add(NotReadable($"{at}/foreignKey", $"The foreign key is a readable property of {related.Name}."));
        CheckSame(count["where"], $"{at}/where", related, errors);
    }

    private void CheckLookup(JsonObject lookup, string at, EntityRegistration entity, IReadOnlyList<string> fields, List<DefinitionFieldError> errors)
    {
        if (!IsNamed(lookup["name"])) errors.Add(Required($"{at}/name", "A lookup needs a name (the column key)."));
        if (EntityJson.Str(lookup["foreignKey"]) is not { } key || !fields.Contains(key)) errors.Add(NotReadable($"{at}/foreignKey", $"The foreign key of a lookup is one of the fields read from {entity.Name}."));
        if (catalog.Get(EntityJson.Str(lookup["entity"])) is not { } target) errors.Add(UnknownEntity($"{at}/entity", "The looked-up entity is not registered."));
        else if (!target.Readable.Contains(EntityJson.Str(lookup["label"]) ?? "")) errors.Add(NotReadable($"{at}/label", $"The label is a readable property of {target.Name}."));
    }
}
