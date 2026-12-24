using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityChecks;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1152: <c>entity.createMany</c> inserts one row of <c>entity</c> per matching row of one or more source entities, in one save (inside the transaction of <c>action.steps</c>, so a later
/// step such as the parent's status change commits or rolls back with it):
/// <c>{ "entity": "HandoverItem", "sources": [ { "entity": "WorkPermit", "where": { "Status": "Open" }, "sort": "-PermitNumber", "limit": 50, "map": { "HandoverId": { "input": "id" },
/// "ItemType": { "value": "Permit" }, "ReferenceId": { "from": "WorkPermitId" }, "Description": { "template": "{PermitNumber} - {Title}" } } } ], "defaults": { ... }, "limit": 500 }</c>.
/// A map value is a readable property of the source row (<c>from</c>), a constant (<c>value</c>), a value of the invocation (<c>input</c>: a posted value or one an earlier step passed in,
/// such as the parent's id) or a template over the source row's readable fields (<c>template</c>). The where is the grammar of the entity grid (<see cref="EntityFilters"/>). The caller needs
/// Create on the entity and the full read of every source; only the source rows the caller may see under its row scope are copied. More rows than <c>limit</c> (default and at most 5000)
/// refuse the whole step; with <c>batch</c> any number is written, batch by batch in one transaction (SCRUM-1350, <see cref="EntityCreateManyBatches"/>). Returns <c>count</c>. SCRUM-1250 (ERP round 1): the map kind <c>text</c>, a source of text lines and the named <c>permission</c> for the reads are in <see cref="EntityCreateManyInputs"/>.
/// </summary>
public sealed class EntityCreateManyAction(IServiceScopeFactory scopes, EntityCatalog catalog) : EntityWriteAction(scopes, catalog, "entity.createMany"), IStepResultKeys
{
    public const int MaxRows = 5000, MaxSources = 10;   // SCRUM-1250 (ERP round 1): 5000 (was 1000), the cap of the option lists: a snapshot of the open rows of a plant is one step
    private static readonly string[] NotHere = ["map", "required", "transform", "unique", "deny", "validate", "copyFrom", "rows", "redirect"];
    private static readonly string[] Kinds = ["from", "value", "input", "template", "text"];

    protected override string? PermissionOf(EntityRegistration e) => e.CreatePermission;
    protected override bool NeedsMap => false;

    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["count"];

    // ------------------------------------------------------------------ the check of the parameters

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (Catalog.Get(EntityJson.Str(parameters?["entity"])) is not { } child) return errors;
        foreach (var name in NotHere)
            if (parameters![name] is not null) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of entity.createMany (each source has its own map)."));
        CheckLimit(parameters!, "", errors);
        EntityCreateManyBatches.Check(parameters!, errors);   // SCRUM-1350
        if (parameters!["sources"] is not JsonArray { Count: >= 1 and <= MaxSources } sources) errors.Add(Required("/sources", $"sources lists 1 to {MaxSources} sources {{ entity, where, sort, limit, map }}."));
        else foreach (var (source, at) in Objects(sources, "/sources", "A source is an object { entity, where, sort, limit, map }.", errors)) CheckSource(source, at, child, errors);
        return errors;
    }

    private static void CheckLimit(JsonObject node, string at, List<DefinitionFieldError> errors)
    {
        if (node["limit"] is { } limit && KindChecks.Int(limit) is not (>= 1 and <= MaxRows)) errors.Add(OutOfRange($"{at}/limit", $"limit is a whole number from 1 to {MaxRows}."));
    }

    private void CheckSource(JsonObject source, string at, EntityRegistration child, List<DefinitionFieldError> errors)
    {
        if (EntityCreateManyInputs.IsLines(source)) { errors.AddRange(EntityCreateManyInputs.CheckLines(source, child, at)); return; }   // SCRUM-1250 (ERP round 1): the lines of a text as a source
        if (EntityCreateManyModels.Is(source)) { errors.AddRange(EntityCreateManyModels.Check(source, child, at, MaxRows)); return; }   // SCRUM-1350: the rows of a model as a source
        if (Catalog.Get(EntityJson.Str(source["entity"])) is not { } from) { errors.Add(UnknownEntity($"{at}/entity", "The source entity is not registered.")); return; }
        foreach (var (name, _) in source)
            if (!CatalogInputs.Of("action:entity.createMany.source").Contains(name)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of a source."));
        if (source["where"] is { } where)
        {
            if (where is JsonObject w) errors.AddRange(EntityFilters.Validate(from, w, $"{at}/where", Catalog, allowParams: true));   // SCRUM-1350: param:name is a value of the step
            else errors.Add(Wrong($"{at}/where", "where is an object, as in the entity grid."));
            if (EntityFilters.HasLookup(where)) errors.Add(Wrong($"{at}/where", "A value read through another entity is allowed only in the where of an entity grid or options list."));
        }
        if (source["sort"] is { } sort && !IsSort(sort, from)) errors.Add(NotReadable($"{at}/sort", $"sort is a readable property of {from.Name}, with - for descending."));
        CheckLimit(source, at, errors);
        if (source["map"] is not JsonObject { Count: > 0 } map) { errors.Add(Required($"{at}/map", "map is required: property of the new row to its value.")); return; }
        foreach (var (property, spec) in map)
        {
            if (!child.Writable.Contains(property) || Settable(child, property) is null) errors.Add(NotWritable($"{at}/map/{property}", $"'{property}' is not a writable property of {child.Name}."));
            if (spec is not JsonObject { Count: 1 } one || !Kinds.Contains(one.First().Key)) errors.Add(Wrong($"{at}/map/{property}", "A map value is one of { from }, { value }, { input }, { template } or { text }."));
            else if (WrongValue(one.First(), from) is { } wrong) errors.Add(NotReadable($"{at}/map/{property}/{one.First().Key}", wrong));
        }
    }

    /// <summary>What a map value should be when it is not; null when it is right.</summary>
    private string? WrongValue(KeyValuePair<string, JsonNode?> spec, EntityRegistration from)
    {
        var text = EntityJson.Str(spec.Value);
        var (fits, message) = spec.Key switch
        {
            "from" => (text is not null && from.Readable.Contains(text) && Settable(from, text) is not null, $"from is a readable property of {from.Name}."),
            "value" => (spec.Value is null or JsonValue, "value is a text, a number, true, false or null."),
            "input" => (!string.IsNullOrWhiteSpace(text), "input is the name of a value of the action (a posted value or one an earlier step passed in)."),
            // SCRUM-1250 (ERP round 1): a text with pointed-to and formatted places, nothing dropped
            "text" => (EntityCreateManyInputs.Fits(text, from, Catalog), $"text names readable properties of {from.Name} or of a row it points to ({{Number}} - {{Parent.Name}} - {{Date:yyyy-MM-dd}})."),
            _ => (EntityLabel.Reads(text, from.Readable.Contains), $"template names readable properties of {from.Name} ({{Code}} - {{Name}})."),
        };
        return fits ? null : message;
    }

    // ------------------------------------------------------------------ the rights

    private static IEnumerable<JsonObject> Sources(JsonObject p) => (p["sources"] as JsonArray ?? []).OfType<JsonObject>();

    /// <summary>SCRUM-1283: every source entity must be readable (the check the run makes before it reads each one, asked for all of them first).</summary>
    protected override async Task<GateResult> GateMoreAsync(IServiceProvider services, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        foreach (var source in Sources(p))
        {
            if (EntityCreateManyInputs.IsLines(source)) continue;
            if (EntityCreateManyModels.Is(source))   // SCRUM-1350
            {
                var gate = await EntityCreateManyModels.GateAsync(services, source, EntityJson.Str(p["permission"]), invocation.Roles, ct);
                if (gate.Refusal is not null) return gate;
                continue;
            }
            if (Catalog.Get(EntityJson.Str(source["entity"])) is not { } from || source["map"] is not JsonObject map) return GateResult.Stop(NotSetUp());
            if (!await MayReadSourceAsync(services, from, map, p, invocation, ct)) return GateResult.Deny(NotAllowed());
        }
        return GateResult.Pass;
    }

    /// <summary>
    /// SCRUM-1250 (ERP round 1): the read of a source and of the entities its templates point to: the step's named <c>permission</c> stands for it (the gate has asked it), else each one's own read right.
    /// </summary>
    private async Task<bool> MayReadSourceAsync(IServiceProvider services, EntityRegistration from, JsonObject map, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (EntityJson.Str(p["permission"]) is { Length: > 0 }) return true;
        if (!await EntityAccess.CanReadAsync(services, from, invocation.Roles, ct)) return false;
        foreach (var reference in EntityCreateManyInputs.References(map))
            if (EntityCreateManyInputs.Target(from, reference, Catalog) is not { } target || !await EntityAccess.CanReadAsync(services, target, invocation.Roles, ct)) return false;
        return true;
    }

    // ------------------------------------------------------------------ the run

    protected override async Task<ActionOutcome> RunAsync(PEMSDbContext db, EntityRegistration entity, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(Scopes);
        var user = SignedInUser.From(scope.ServiceProvider, invocation.UserName);
        var cap = EntityCreateManyBatches.Cap(p, MaxRows);
        var created = new List<object>();
        foreach (var source in Sources(p))
        {
            if (source["map"] is not JsonObject map) return NotSetUp();
            var room = cap == int.MaxValue ? cap : cap - created.Count + 1;   // one more than the room left tells "too many"
            var take = Math.Min(KindChecks.Int(source["limit"]) ?? int.MaxValue, room);
            var (rows, unread) = await ReadSourceAsync(scope.ServiceProvider, db, entity, p, source, map, invocation, user, take, ct);
            if (unread is not null) return unread;
            foreach (var valueOf in rows)
            {
                if (created.Count == cap) return ActionOutcome.Refused(Msg($"More than {cap} rows would be created.", $"بیش از {cap} ردیف ساخته می‌شود."));
                var row = Activator.CreateInstance(entity.ClrType)!;
                foreach (var (name, spec) in map)
                {
                    var property = entity.ClrType.GetProperty(name)!;
                    var value = EntityJson.Convert(property.PropertyType, valueOf((JsonObject)spec!));
                    if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(Msg("The value is not valid.", "مقدار معتبر نیست."));
                    EntityJson.SetValue(property, row, value);
                }
                ApplyDefaults(entity, p, row, user);
                if (await StampAsync(db, entity, row, invocation, ct) is { } unowned) return unowned;
                entity.BeforeCreate?.Invoke(row);
                created.Add(row);
            }
        }
        await EntityCreateManyBatches.SaveAsync(db, created, EntityCreateManyBatches.Size(p), ct);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["count"] = created.Count.ToString(CultureInfo.InvariantCulture) });
    }

    /// <summary>The rows of one source, each as what it gives for a map value; or why they may not be read.</summary>
    private async Task<(IEnumerable<Func<JsonObject, string?>> Rows, ActionOutcome? Refused)> ReadSourceAsync(IServiceProvider services, PEMSDbContext db, EntityRegistration entity, JsonObject p, JsonObject source,
        JsonObject map, ActionInvocation invocation, SignedInUser user, int take, CancellationToken ct)
    {
        if (EntityCreateManyInputs.IsLines(source))
        {
            // SCRUM-1250 (ERP round 1): one row per non-empty line of the named value
            Func<JsonObject, string?> OfLine(string line) => spec => spec.ContainsKey("from") ? line : ValueOf(spec, entity, line, invocation, null);
            return (EntityCreateManyInputs.Lines(invocation.Values.GetValueOrDefault(EntityJson.Str(source["lines"]) ?? "")).Select(OfLine), null);
        }
        if (EntityCreateManyModels.Is(source))
        {
            // SCRUM-1350: one row per row of a model
            try
            {
                var (read, refused) = await EntityCreateManyModels.ReadAsync(services, db, source, EntityJson.Str(p["permission"]), invocation, take, ct);
                Func<JsonObject, string?> OfModel(Dictionary<string, object?> row) => spec => EntityCreateManyModels.Value(spec, row, read!, invocation.Values);
                return refused is null ? (read!.Rows.Select(OfModel), null) : ([], refused);
            }
            catch (GridQueryException) { return ([], NotSetUp()); }
        }
        if (Catalog.Get(EntityJson.Str(source["entity"])) is not { } from) return ([], NotSetUp());
        if (!await MayReadSourceAsync(services, from, map, p, invocation, ct)) return ([], NotAllowed());
        var where = EntityFilters.BindParams(source["where"] as JsonObject, name => invocation.Values.GetValueOrDefault(name));
        if (where is null && source["where"] is JsonObject) return ([], null);   // SCRUM-1350: a required param:name without a value copies nothing (never every row)
        var visible = await EntityRows.VisibleAsync(services, db, from, invocation.Roles, invocation.UserName, ct, catalog: Catalog);
        List<object> found;
        try
        {
            found = await EntityExpressions.Call<Task<List<object>>>(typeof(EntityCreateManyAction), nameof(ReadAsync), [from.ClrType],
                db, from, visible, EntityFilters.AllFromWhere(where, user), EntityJson.Str(source["sort"]), take, Catalog, ct);
        }
        catch (GridQueryException) { return ([], NotSetUp()); }
        var references = EntityCreateManyInputs.References(map);
        var rows = new List<Func<JsonObject, string?>>(found.Count);
        foreach (var row in found)
        {
            var pointed = references.Count == 0 ? null : await EntityCreateManyInputs.PointedAsync(db, from, row, references, ct);
            rows.Add(spec => ValueOf(spec, from, row, invocation, pointed));
        }
        return (rows, null);
    }

    /// <summary>The text of one map value for one source row; null stays null.</summary>
    private static string? ValueOf(JsonObject spec, EntityRegistration from, object sourceRow, ActionInvocation invocation, IReadOnlyDictionary<string, object?>? pointed)
    {
        var (kind, node) = spec.First();
        string? Field(string name) => from.ClrType.GetProperty(name)?.GetValue(sourceRow) is { } v ? EntityJson.Show(v) : null;
        return kind switch
        {
            "from" => Field(EntityJson.Str(node)!),
            "value" => node is JsonValue text && text.GetValueKind() == JsonValueKind.String ? (string?)text : node?.ToJsonString(),
            "input" => invocation.Values.GetValueOrDefault(EntityJson.Str(node)!),
            "text" => EntityCreateManyInputs.Compose(EntityJson.Str(node)!, sourceRow, pointed ?? new Dictionary<string, object?>()),   // SCRUM-1250 (ERP round 1)
            _ => EntityLabel.Format(EntityJson.Str(node)!, Field),
        };
    }

    /// <summary>The source rows the caller may see that pass the where, in the given order (the key when none), at most <paramref name="take"/>.</summary>
    private static async Task<List<object>> ReadAsync<T>(PEMSDbContext db, EntityRegistration entity, LambdaExpression? visible, IReadOnlyList<GridFilter> filters, string? sort, int take,
        EntityCatalog catalog, CancellationToken ct) where T : class
    {
        var query = EntityFilters.Apply(EntityRows.Of<T>(db, visible), entity, filters, catalog);
        return (await EntityExpressions.Ordered(query, string.IsNullOrEmpty(sort) ? entity.KeyProperty : sort).Take(take).ToListAsync(ct)).Cast<object>().ToList();
    }
}
