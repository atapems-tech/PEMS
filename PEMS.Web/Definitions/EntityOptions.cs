using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The options of a field from a registered entity: <c>{ "kind": "provider", "provider": "entity-options", "parameters": { "entity": "MaterialCategory", "value": "MaterialCategoryId", "label": "Name", "active": "IsActive" } }</c>.
/// SCRUM-1054: <c>label</c> may be an <see cref="EntityLabel"/> template (<c>"{Code} - {Name}"</c>) with an optional <c>labelFallback</c> property (E2); <c>where</c> is the entity grid's fixed
/// where (plain values are equality, the other forms go through <see cref="EntityFilters"/>), <c>orderBy</c> lists properties (<c>"-"</c> for descending; without it the options are ordered by
/// label) and <c>limit</c> caps the rows (1 to 5000; 2000 when not set) (E4). Every property named must be readable, and a read grant must cover it.
/// </summary>
public sealed class EntityOptionsProvider(IServiceScopeFactory scopes, EntityCatalog catalog) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    /// <summary>
    /// SCRUM-1283: the rights part of the load that needs no row: a full read or a read grant that covers every property read (SCRUM-1054): the value, the plain placeholders of the label, the keys of
    /// its related placeholders, the fallback, active, a plain <paramref name="where"/> (its parameters bound) and the order; a path and a computed where are held by <see cref="EntityFilters"/>.
    /// SCRUM-1301: and the read of every lookup of the where (<see cref="EntityLookups.MayResolveAsync"/>). The load and <see cref="MayAsync"/> ask this one check.
    /// </summary>
    private async Task<bool> GateAsync(IServiceProvider services, IReadOnlySet<string> readable, EntityRegistration entity, DataSourceRequest request, JsonObject? where, CancellationToken ct)
    {
        var p = request.Parameters;
        var label = p.GetValueOrDefault("label") ?? "";
        var related = EntityLabel.Fields(label).Where(EntityLabel.IsRelated).Select(f => Related(entity, f, catalog)).ToList();
        if (related.Any(r => r is null)) return true;   // not set up: refused for the definition, not for the user
        IEnumerable<string?> used = [p.GetValueOrDefault("value"), .. EntityLabel.Fields(label).Where(f => !EntityLabel.IsRelated(f)), .. related.Select(r => r!.Value.Key), p.GetValueOrDefault("labelFallback"),
            p.GetValueOrDefault("active"), .. EntityFilters.EntryNames(where).Where(k => k != EntityFilters.ComputedKey && !k.Contains('.')), .. OrderBy(p.GetValueOrDefault("orderBy")).Select(o => o.TrimStart('-'))];
        if (!EntityAccess.Covers(readable, entity, used.OfType<string>().Where(u => u.Length > 0))) return false;
        return where is null || !EntityFilters.HasLookup(where) || await EntityLookups.MayResolveAsync(where, services, request.Roles, catalog, ct);
    }

    private static JsonObject? WhereOf(DataSourceRequest request) => JsonNode.Parse(request.Parameters.GetValueOrDefault("where") ?? "{}") as JsonObject;

    /// <summary>SCRUM-1250 (E6b): the parameters that name the model and its lookup field whose choices these are (<c>"labelWith": "model"</c>, <see cref="ModelLabelWith"/>).</summary>
    public const string ModelParameter = "model", FieldParameter = "field";

    /// <summary>
    /// SCRUM-1250 (E6b): what a reader may read through the model the parameters name: the entity's key, the field's targetLabel and the active property, when the model's lookup field asks
    /// for <c>"labelWith": "model"</c>, points to this entity, the request's value is the key and its label the targetLabel, and the reader may read the model. Null otherwise (the entity's
    /// own rights decide). Nothing else of the entity is covered, so a where, an order or a fallback on another property is refused by the gate as before.
    /// </summary>
    private static async Task<IReadOnlySet<string>?> ThroughModelAsync(IServiceProvider services, EntityRegistration entity, DataSourceRequest request, CancellationToken ct)
    {
        var p = request.Parameters;
        if (p.GetValueOrDefault(ModelParameter) is not { Length: > 0 } modelKey || p.GetValueOrDefault(FieldParameter) is not { Length: > 0 } fieldName) return null;
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(modelKey, ct) is not { IsModel: true } model) return null;
        var label = p.GetValueOrDefault("label") ?? "";
        if (!ModelLabelWith.Covers(model.Field(fieldName), entity.Name, label) || p.GetValueOrDefault("value") != entity.KeyProperty) return null;
        if (!await RecordAccess.CanReadAsync(services, model, request.Roles, ct)) return null;
        return ThroughModel(entity.KeyProperty, label, p.GetValueOrDefault("active"));
    }

    /// <summary>What a reader of the model reads of the entity: its key, the label (SCRUM-1250, wave 2, Tasks: and each plain property of a label template such as
    /// <c>"{FirstName} {LastName}"</c>, which the gate asks one by one) and the active property.</summary>
    public static IReadOnlySet<string> ThroughModel(string keyProperty, string label, string? active)
    {
        var through = new HashSet<string>(StringComparer.Ordinal) { keyProperty, label };
        through.UnionWith(EntityLabel.Fields(label).Where(f => !EntityLabel.IsRelated(f)));
        if (active is { Length: > 0 }) through.Add(active);
        return through;
    }

    /// <summary>SCRUM-1250 (E6b): the properties the reader may read: through the model when the parameters ask for it and it applies, else the entity's own rights (SCRUM-1171).</summary>
    private static async Task<IReadOnlySet<string>?> ReadableAsync(IServiceProvider services, EntityRegistration entity, DataSourceRequest request, CancellationToken ct)
        => await ThroughModelAsync(services, entity, request, ct) ?? await EntityAccess.ReadableAsync(services, entity, request.Roles, ct);

    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (catalog.Get(request.Parameters.GetValueOrDefault("entity")) is not { } entity) return true;
        using var scope = scopes.CreateScope();
        if (await ReadableAsync(scope.ServiceProvider, entity, request, ct) is not { } readable) return false;
        try { return await GateAsync(scope.ServiceProvider, readable, entity, request, EntityFilters.BindForRights(WhereOf(request), name => request.Query?.GetValueOrDefault(name)), ct); }
        catch (System.Text.Json.JsonException) { return true; }   // a malformed definition: refused for that, not for the user
    }

    public string Key => "entity-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var entity = catalog.Get(EntityJson.Str(parameters?["entity"]));
        if (entity is null) return [new("/entity", "unknown-entity", "Def_Err_UnknownEntity", $"parameters.entity must be one of: {string.Join(", ", catalog.Names)}.")];
        var errors = new List<DefinitionFieldError>();
        if (EntityRows.CheckPurpose(entity, parameters!["rows"]) is { } wrongRows) errors.Add(wrongRows);   // SCRUM-1184
        if (!entity.Readable.Contains(EntityJson.Str(parameters!["value"]) ?? "")) errors.Add(new("/value", "not-readable", "Def_Err_NotReadable", $"parameters.value must be a readable property of {entity.Name}."));
        var label = EntityJson.Str(parameters["label"]);
        if (!EntityLabel.IsWellFormed(label) || EntityLabel.Fields(label).Any(f => EntityLabel.IsRelated(f) ? Related(entity, f, catalog) is null : !entity.Readable.Contains(f)))
            errors.Add(new("/label", "not-readable", "Def_Err_NotReadable", $"parameters.label must be a readable property of {entity.Name} or a template of readable properties ({{Code}} - {{Name}}); a placeholder may name a readable property of a related row, one reference away, whose entity has no row scope ({{Discipline.Name}})."));
        if (parameters["labelFallback"] is JsonNode lf && (EntityJson.Str(lf) is not { } fallback || !entity.Readable.Contains(fallback)))
            errors.Add(new("/labelFallback", "not-readable", "Def_Err_NotReadable", $"parameters.labelFallback must be a readable property of {entity.Name}."));
        if (parameters["active"] is not null && entity.ClrType.GetProperty(EntityJson.Str(parameters["active"]) ?? "")?.PropertyType != typeof(bool)) errors.Add(new("/active", "not-bool", "Def_Err_Type", "parameters.active must be a bool property."));
        // SCRUM-1054 (E4): the grid's fixed where, an order and a cap
        if (parameters["where"] is { } where)
        {
            if (where is JsonObject w) errors.AddRange(EntityFilters.Validate(entity, w, "/where", catalog, allowParams: true));   // SCRUM-1191: param:<name> from the field's optionsArgs
            else errors.Add(new("/where", "wrong-type", "Def_Err_Type", "parameters.where is an object (the entity grid's where)."));
        }
        if (parameters["orderBy"] is { } orderBy)
        {
            IReadOnlyList<string> names = orderBy is JsonArray ? EntityJson.Names(orderBy) : EntityJson.Str(orderBy) is { } one ? [one] : [];
            if (names.Count == 0) errors.Add(new("/orderBy", "wrong-type", "Def_Err_Type", "parameters.orderBy is a property or a list of properties (\"-\" for descending)."));
            foreach (var n in names)
                if (!entity.Readable.Contains(n.TrimStart('-')) || !EntityJson.Supported(entity.ClrType.GetProperty(n.TrimStart('-'))?.PropertyType ?? typeof(object)))
                    errors.Add(new("/orderBy", "not-readable", "Def_Err_NotReadable", $"'{n}' is not a readable property of {entity.Name}."));
        }
        if (parameters["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var max) && max is >= 1 and <= MaxRows))
            errors.Add(new("/limit", "wrong-type", "Def_Err_Type", $"parameters.limit is a whole number from 1 to {MaxRows}."));
        // SCRUM-1250 (E6b): model and field come together: the model (module.model) and its lookup field that reads its label with the model's right
        if ((parameters[ModelParameter] is null) != (parameters[FieldParameter] is null)
            || parameters[ModelParameter] is { } throughModel && (!RecordSql.IsModelKey(EntityJson.Str(throughModel) ?? "", out _, out _) || !Slug.IsValid(EntityJson.Str(parameters[FieldParameter]))))
            errors.Add(new("/" + ModelParameter, "wrong-type", "Def_Err_Type", "parameters.model (module.model) and parameters.field (its lookup field with labelWith model) come together."));
        // SCRUM-1250 (wave 2, P7): fixed options before the rows, and the rows that have a row of another model (or entity) left out; the match is to the value of the options
        OptionInputs.CheckFirst(parameters, errors);
        OptionInputs.CheckExclude(parameters, errors, single: true, ownValue: EntityJson.Str(parameters["value"]));
        OptionInputs.CheckOnly(parameters, errors, n => entity.ClrType.GetProperty(n) is { } pi && EntityJson.Supported(pi.PropertyType));   // SCRUM-1250 (wave 2d)
        OptionInputs.CheckKeepCurrent(parameters, errors);
        return errors;
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, P7): the option values <c>exclude</c> leaves out: the values of its member field over the member rows that hold its where (<c>param:name</c> from the request).
    /// Empty without an exclude; null when a required parameter is missing or the exclude is not set up (no option is offered then, fail closed).
    /// </summary>
    internal static async Task<IReadOnlySet<string>?> ExcludedAsync(PEMSDbContext db, DataSourceRequest request, CancellationToken ct)
    {
        if (request.Parameters.GetValueOrDefault("exclude") is not { } json) return new HashSet<string>(StringComparer.Ordinal);
        return JsonNode.Parse(json) is JsonObject exclude ? await MemberValuesAsync(db, request, exclude, ct) : null;
    }

    /// <summary>The distinct member values of one set (<c>exclude</c>, or a set of <c>only</c>) with its where bound from the request; null when a parameter is missing or the set is not set up.</summary>
    private static async Task<IReadOnlySet<string>?> MemberValuesAsync(PEMSDbContext db, DataSourceRequest request, JsonObject set, CancellationToken ct)
    {
        if (set["where"] is JsonObject where && EntityFilters.HasParam(where))
        {
            if (EntityFilters.BindParams(where, name => request.Query?.GetValueOrDefault(name)) is not { } bound) return null;
            set = new JsonObject(set.Where(p => p.Key != "where").Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))) { ["where"] = bound };
        }
        var parameters = new List<object?>();
        if (RecordWhere.MemberValuesSql(set, v => { parameters.Add(v); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }) is not { } sql) return null;
        return (await RecordDb.RowsAsync(db, sql, parameters, ["v"], ct)).Select(r => EntityJson.Show(r["v"])).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2d): the where with the <c>only</c> restriction put in (see <see cref="OptionInputs"/>) and the properties its sets match (the engine adds them, so they need no read right of
    /// the reader: they only filter). Without <c>only</c>, or while its <c>when</c> parameter is not given, the where as it was; null when no row can pass.
    /// </summary>
    internal static async Task<(JsonObject? Where, IReadOnlySet<string> Owns, bool Open)> OnlyAsync(PEMSDbContext db, DataSourceRequest request, JsonObject? where, CancellationToken ct)
    {
        var none = new HashSet<string>(StringComparer.Ordinal);
        if (request.Parameters.GetValueOrDefault("only") is not { } json || JsonNode.Parse(json) is not JsonObject only || only["any"] is not JsonArray any) return (where, none, true);
        if (EntityJson.Str(only["when"]) is { } when && string.IsNullOrWhiteSpace(request.Query?.GetValueOrDefault(when))) return (where, none, true);
        var branches = new List<JsonObject>();
        var owns = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in any.OfType<JsonObject>())
        {
            if (set["match"] is not JsonObject { Count: 1 } match || EntityJson.Str(match.First().Value) is not { } own) return (null, none, false);
            owns.Add(own);
            if (await MemberValuesAsync(db, request, set, ct) is not { } values) return (null, none, false);
            if (values.Count > 0) branches.Add(OptionInputs.InBranch(own, values));
        }
        return (OptionInputs.WithBranches(where, branches), owns, false);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2d): the option of <c>keepCurrent</c>: the value the stored row (the model's field, the row of the request's id) holds, when the options left it out, read with its label (the
    /// name with the suffix); the options as they were when there is no such row, no value or the value is among them.
    /// </summary>
    private static async Task<IReadOnlyList<FieldOption>> KeepCurrentAsync(PEMSDbContext db, DataSourceRequest request, IReadOnlyList<FieldOption> options, Func<JsonObject, Task<IReadOnlyList<FieldOption>>> read, CancellationToken ct)
    {
        if (request.Parameters.GetValueOrDefault("keepCurrent") is not { } json || JsonNode.Parse(json) is not JsonObject keep) return options;
        var id = EntityJson.Str(keep["id"]) is { } named && named.StartsWith("param:", StringComparison.Ordinal) ? request.Query?.GetValueOrDefault(named[6..]) : null;
        if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var rowId)
            || ModelAdoptions.TableOf(request.Parameters.GetValueOrDefault(ModelParameter)) is not { } table
            || request.Parameters.GetValueOrDefault(FieldParameter) is not { } field || !table.Columns.TryGetValue(field, out var column) || !table.Columns.TryGetValue("id", out var key)) return options;
        var rows = await RecordDb.RowsAsync(db, $"SELECT {column} FROM {table.Table} WHERE {key} = @p0;", new List<object?> { rowId }, ["v"], ct);
        if (rows.Count != 1 || rows[0]["v"] is null or DBNull || EntityJson.Show(rows[0]["v"]) is not { Length: > 0 } current || options.Any(o => o.Value == current)) return options;
        var found = await read(new JsonObject { [request.Parameters.GetValueOrDefault("value")!] = current });
        if (found.Count == 0) return options;
        var suffix = keep["suffix"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Empty;
        return [.. options, new FieldOption { Value = current, Label = OptionInputs.Marked(found[0].Label.ToString(), suffix) }];
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        var entity = catalog.Get(request.Parameters.GetValueOrDefault("entity")) ?? throw new InvalidOperationException("unknown entity");
        using var scope = scopes.CreateScope();
        var readable = await ReadableAsync(scope.ServiceProvider, entity, request, ct);   // SCRUM-1171: the full read or a read grant that covers value, label and active; SCRUM-1250 (E6b): or the model's
        if (readable is null) return [];
        var p = request.Parameters;
        var label = p.GetValueOrDefault("label") ?? "";
        // SCRUM-1177 (B9): a related placeholder ({Discipline.Name}) reads the reference's key here (a read grant must hold it, like any other property) and the related property under the
        // related entity's own rights (its full read or a grant); a part the reader may not see is left empty and drops with the text that joins it
        var related = EntityLabel.Fields(label).Where(EntityLabel.IsRelated).Select(f => (Field: f, Reference: Related(entity, f, catalog))).ToList();
        if (related.Any(r => r.Reference is null)) return [];   // the catalog no longer has the reference the definition was checked with
        var where = WhereOf(request);
        // SCRUM-1191 (E1): a parameter of the where comes from the request's query (the form field's optionsArgs, as operation-options reads param:); a missing one gives no option
        if (EntityFilters.HasParam(where) && (where = EntityFilters.BindParams(where, name => request.Query?.GetValueOrDefault(name))) is null) return [];
        if (!await GateAsync(scope.ServiceProvider, readable, entity, request, where, ct)) return [];   // SCRUM-1054, SCRUM-1283: the gate MayAsync asks, with the where this request binds
        if (EntityFilters.HasLookup(where) && (where = await EntityLookups.ResolveAsync(where!, scope.ServiceProvider, request.Roles, request.UserName, catalog, ct)) is null) return [];   // SCRUM-1194
        var orderBy = OrderBy(p.GetValueOrDefault("orderBy"));
        if (request.Search is not null) orderBy = [.. orderBy.Length > 0 ? orderBy : EntityLabel.Fields(label).Where(f => !EntityLabel.IsRelated(f)), p.GetValueOrDefault("value")!];   // SCRUM-1384: pages need one order
        var limit = request.Search is { } search ? search.Rows : int.TryParse(p.GetValueOrDefault("limit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cap) && cap is >= 1 and <= MaxRows ? cap : DefaultRows;
        var shown = new Dictionary<string, (PropertyInfo Navigation, PropertyInfo Property)>(StringComparer.Ordinal);
        foreach (var (field, reference) in related)
        {
            var (target, navigation, _, property) = reference!.Value;
            var targetReadable = await EntityAccess.ReadableAsync(scope.ServiceProvider, target, request.Roles, ct);
            if (targetReadable is not null && EntityAccess.Covers(targetReadable, target, [property])) shown[field] = (navigation, target.ClrType.GetProperty(property)!);
        }
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var visible = await EntityRows.VisibleAsync(scope.ServiceProvider, db, entity, request.Roles, request.UserName, ct, catalog: catalog, purpose: p.GetValueOrDefault("rows"));   // SCRUM-1154, SCRUM-1184
        var method = typeof(EntityOptionsProvider).GetMethod(nameof(Load), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity.ClrType);
        try
        {
            // SCRUM-1250 (wave 2d): only puts the sets' branches into the where; their properties only filter, so the reader's read set is widened by them for this read
            var (restricted, owns, _) = await OnlyAsync(db, request, where, ct);
            if (request.Parameters.GetValueOrDefault("only") is not null && restricted is null) return [];
            var read = owns.Count == 0 ? readable : new HashSet<string>(readable.Concat(owns), StringComparer.Ordinal);
            Task<IReadOnlyList<FieldOption>> Read(JsonObject? whereOf, string? active, IReadOnlySet<string> allowed, int take)
                => (Task<IReadOnlyList<FieldOption>>)method.Invoke(null, [db, entity, p.GetValueOrDefault("value")!, label, p.GetValueOrDefault("labelFallback"), active, whereOf, orderBy, take,
                    visible, catalog, allowed, SignedInUser.From(scope.ServiceProvider, request.UserName), shown, request.Search, ct])!;
            var options = await Read(restricted, p.GetValueOrDefault("active"), read, limit);
            // SCRUM-1250 (wave 2, P7): without the inputs the options are returned as they were read
            if (p.GetValueOrDefault("exclude") is null && p.GetValueOrDefault("first") is null && p.GetValueOrDefault("keepCurrent") is null) return options;
            if (await ExcludedAsync(db, request, ct) is not { } excluded) return [];
            if (excluded.Count > 0) options = options.Where(o => !excluded.Contains(o.Value)).ToList();
            options = await KeepCurrentAsync(db, request, options, one => Read(one, null, new HashSet<string>(readable.Append(p.GetValueOrDefault("value")!), StringComparer.Ordinal), 1), ct);
            return OptionInputs.WithFirst(p.GetValueOrDefault("first"), options);
        }
        catch (GridQueryException) { return []; }   // a where the reader's rights refuse (a path under a read grant): no options, as for an uncovered field
    }

    public bool Searches(IReadOnlyDictionary<string, string?> parameters) => OptionSearch.InDatabase(parameters);

    /// <summary>The highest <c>limit</c> a definition may set, for options and for the entity grid (SCRUM-1076: 5000, so a list that had a cap of 3000 keeps it).</summary>
    public const int MaxRows = 5000;

    /// <summary>The most options one list returns when the definition sets no <c>limit</c>.</summary>
    public const int DefaultRows = 2000;

    private static string[] OrderBy(string? orderBy)
        => string.IsNullOrWhiteSpace(orderBy) ? [] : orderBy.TrimStart().StartsWith('[') ? EntityJson.Names(JsonNode.Parse(orderBy)).Where(n => n.Length > 0).ToArray() : [orderBy];

    /// <summary>
    /// SCRUM-1177 (B9): what a related placeholder (<c>Discipline.Name</c>) reads: the related entity, the reference, the key it goes through and the property; null when the first part is not a
    /// reference to a registered entity whose key is readable here (<see cref="EntityFilters.Reference"/>), the property is not readable there, or the related entity has a row scope (a label
    /// never shows a related row its reader may not see).
    /// </summary>
    private static (EntityRegistration Target, PropertyInfo Navigation, string Key, string Property)? Related(EntityRegistration entity, string field, EntityCatalog catalog)
    {
        var dot = field.IndexOf('.');
        var target = EntityFilters.Reference(entity, field[..dot], catalog, out var navigation, out var key);
        var property = field[(dot + 1)..];
        return target is null || navigation is null || key is null || target.RowScope is not null || !target.Readable.Contains(property) ? null : (target, navigation, key, property);
    }

    private static async Task<IReadOnlyList<FieldOption>> Load<T>(PEMSDbContext db, EntityRegistration entity, string value, string label, string? fallback, string? active, JsonObject? where, string[] orderBy, int limit,
        LambdaExpression? visible, EntityCatalog entities, IReadOnlySet<string> readable, SignedInUser user, IReadOnlyDictionary<string, (PropertyInfo Navigation, PropertyInfo Property)> shown,
        OptionSearch? search, CancellationToken ct) where T : class
    {
        IQueryable<T> query = EntityRows.Of<T>(db, visible);
        foreach (var navigation in shown.Values.Select(s => s.Navigation.Name).Distinct(StringComparer.Ordinal)) query = query.Include(navigation);   // SCRUM-1177 (B9): the related rows a label reads
        var x = Expression.Parameter(typeof(T), "x");
        if (!string.IsNullOrEmpty(active))
            query = query.Where(Expression.Lambda<Func<T, bool>>(Expression.Property(x, active), x));
        // SCRUM-1054 (E4): the grid's fixed where: a plain value is equality, the other forms (operators, a path, the signed-in user's values, a computed comparison) go through EntityFilters
        if (where is not null)
        {
            foreach (var (name, v) in where.Where(w => !EntityFilters.IsFilterForm(w.Key, w.Value)))
            {
                var pi = typeof(T).GetProperty(name)!;
                query = query.Where(Expression.Lambda<Func<T, bool>>(Expression.Equal(Expression.Property(x, pi), Expression.Constant(EntityJson.Convert(pi.PropertyType, v), pi.PropertyType)), x));
            }
            query = EntityFilters.Apply(query, entity, EntityFilters.FromWhere(where, user), entities, readable);
        }
        if (search is not null) query = search.Narrow(query, value, label, shown);
        IOrderedQueryable<T>? ordered = null;
        foreach (var o in orderBy)
        {
            var pi = typeof(T).GetProperty(o.TrimStart('-'))!;
            var key = Expression.Lambda(Expression.Property(x, pi), x);
            var name = (ordered is null ? nameof(Queryable.OrderBy) : nameof(Queryable.ThenBy)) + (o.StartsWith('-') ? "Descending" : "");
            ordered = (IOrderedQueryable<T>)typeof(Queryable).GetMethods().Single(m => m.Name == name && m.GetParameters().Length == 2).MakeGenericMethod(typeof(T), pi.PropertyType).Invoke(null, [ordered ?? query, key])!;
        }
        var vp = typeof(T).GetProperty(value)!;
        var rows = await (ordered ?? query).Take(limit).ToListAsync(ct);
        string? Text(T r, string f) => !EntityLabel.IsRelated(f) ? System.Convert.ToString(typeof(T).GetProperty(f)!.GetValue(r), CultureInfo.InvariantCulture)
            : shown.TryGetValue(f, out var s) && s.Navigation.GetValue(r) is { } parent ? System.Convert.ToString(s.Property.GetValue(parent), CultureInfo.InvariantCulture) : null;
        var options = rows.Select(r => new FieldOption { Value = System.Convert.ToString(vp.GetValue(r), CultureInfo.InvariantCulture) ?? "", Label = TranslatableText.Literal(EntityLabel.Format(label, f => Text(r, f), fallback)) });
        // without an order of the definition the options read by label, as before
        return ordered is null ? options.OrderBy(o => o.Label.ToString(), StringComparer.CurrentCultureIgnoreCase).ToList() : options.ToList();
    }
}
