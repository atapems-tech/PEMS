using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using static PEMS.Web.Definitions.EntityChecks;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The choices of a field from a registered table: <c>{ "kind": "provider", "provider": "entity-options", "parameters": { "entity": "Permission", "value": "PermissionId", "label": "Name", "active": "IsActive" } }</c>.
/// <c>label</c> is a property or an <see cref="EntityLabel"/> template (<c>"{Code} - {Name}"</c>); <c>active</c> keeps the rows where that property is true. The choices of a model's lookup to a table
/// (<see cref="ModelDefaults.EntityOptions"/>) are derived in this form, with <c>model</c> and <c>field</c> when the model gives the right to read the label (SCRUM-1250, E6b).
/// </summary>
public sealed class EntityOptionsProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    public const string ModelParameter = "model", FieldParameter = "field";

    /// <summary>The most choices one list holds; a searched field (SCRUM-1384) reads them a page at a time.</summary>
    public const int MostRows = 2000;

    public string Key => "entity-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public bool Searches(IReadOnlyDictionary<string, string?> parameters) => OptionSearch.InDatabase(parameters);

    /// <summary>The properties the choices read.</summary>
    private static IEnumerable<string> Reads(IReadOnlyDictionary<string, string?> p)
        => EntityLabel.Fields(p.GetValueOrDefault("label")).Append(p.GetValueOrDefault("value")).Append(p.GetValueOrDefault("active")).OfType<string>().Where(n => n.Length > 0);

    /// <summary>
    /// Whether the reader may read the choices: through the model when its lookup <c>field</c> asks for <c>"labelWith": "model"</c>, points to this entity, the value is the key, the label the
    /// field's own, and the reader may read the model; else with the rights of the table.
    /// </summary>
    private static async Task<bool> GateAsync(IServiceProvider services, EntityRegistration entity, DataSourceRequest request, CancellationToken ct)
    {
        var p = request.Parameters;
        if (p.GetValueOrDefault(ModelParameter) is { Length: > 0 } key && p.GetValueOrDefault(FieldParameter) is { Length: > 0 } field && p.GetValueOrDefault("value") == entity.KeyProperty
            && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is { IsModel: true } model
            && ModelLabelWith.Covers(model.Field(field), entity.Name, p.GetValueOrDefault("label") ?? "") && await RecordAccess.CanReadAsync(services, model, request.Roles, ct)) return true;
        return await EntityAccess.ReadableAsync(services, entity, request.Roles, ct) is { } readable && Reads(p).All(readable.Contains);
    }

    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (catalog.Get(request.Parameters.GetValueOrDefault("entity")) is not { } entity) return true;   // not set up: refused for that, not for the user
        using var scope = scopes.CreateScope();
        return await GateAsync(scope.ServiceProvider, entity, request, ct);
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        var entity = catalog.Get(request.Parameters.GetValueOrDefault("entity")) ?? throw new InvalidOperationException("unknown entity");
        using var scope = scopes.CreateScope();
        if (!await GateAsync(scope.ServiceProvider, entity, request, ct)) return [];
        return await Call<Task<IReadOnlyList<FieldOption>>>(typeof(EntityOptionsProvider), nameof(ReadAsync), [entity.ClrType], scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), request, ct);
    }

    private static async Task<IReadOnlyList<FieldOption>> ReadAsync<T>(PEMSDbContext db, DataSourceRequest request, CancellationToken ct) where T : class
    {
        var (value, label) = (request.Parameters.GetValueOrDefault("value")!, request.Parameters.GetValueOrDefault("label")!);
        IQueryable<T> query = db.Set<T>().AsNoTracking();
        var x = Expression.Parameter(typeof(T), "x");
        if (request.Parameters.GetValueOrDefault("active") is { Length: > 0 } active) query = query.Where(Where<T>(Expression.Property(x, active), x));
        if (request.Search is { } search)   // SCRUM-1384: pages need one order in the database
        {
            query = search.Narrow(query, value, label);
            foreach (var (field, i) in EntityLabel.Fields(label).Append(value).Select((f, i) => (f, i))) query = Ordered(query, field, then: i > 0);
        }
        var rows = await query.Take(request.Search?.Rows ?? MostRows).ToListAsync(ct);
        string Text(T row, string name) => Convert.ToString(typeof(T).GetProperty(name)!.GetValue(row), CultureInfo.InvariantCulture) ?? "";
        var options = rows.Select(r => new FieldOption { Value = Text(r, value), Label = TranslatableText.Literal(EntityLabel.Format(label, f => Text(r, f))) });
        return request.Search is null ? options.OrderBy(o => o.Label.ToString(), StringComparer.CurrentCultureIgnoreCase).ToList() : options.ToList();
    }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        if (catalog.Get(EntityJson.Str(parameters?["entity"])) is not { } entity) return [NoEntity(catalog)];
        var errors = new List<DefinitionFieldError>();
        if (!entity.Readable.Contains(EntityJson.Str(parameters!["value"]) ?? "")) errors.Add(NotReadable("/value", $"parameters.value must be a readable property of {entity.Name}."));
        if (!EntityLabel.Reads(EntityJson.Str(parameters["label"]), entity.Readable.Contains))
            errors.Add(NotReadable("/label", $"parameters.label must be a readable property of {entity.Name} or a template of readable properties ({{Code}} - {{Name}})."));
        if (parameters["active"] is { } active && entity.ClrType.GetProperty(EntityJson.Str(active) ?? "")?.PropertyType != typeof(bool)) errors.Add(new("/active", "not-bool", "Def_Err_Type", "parameters.active must be a bool property."));
        if ((parameters[ModelParameter] is null) != (parameters[FieldParameter] is null)
            || parameters[ModelParameter] is { } model && (!RecordSql.IsModelKey(EntityJson.Str(model) ?? "", out _, out _) || !Slug.IsValid(EntityJson.Str(parameters[FieldParameter]))))
            errors.Add(Wrong("/" + ModelParameter, "parameters.model (module.model) and parameters.field (its lookup field with labelWith model) come together."));
        return errors;
    }
}
