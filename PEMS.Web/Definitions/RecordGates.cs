using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, batch B; P19, P22): named row gates of a model. Row access says which rows a user SEES; a gate says what the user may DO with a row he sees:
//   "access": { "gates": { "edit":   { "permission": "Task.Edit", "where": { "is-active": true }, "any": ["involved", "lead"], "message": { "fa": "...", "en": "..." } },
//                          "unlink": { "anyOf": [ { "on": "source", "gate": "edit" }, { "on": "target", "gate": "edit" } ] },
//                          "create": { "permission": "Item.Create", "values": { "exists": { "model": "example.member", "match": { "work-space": "work-space" }, "employee": "employee" } } } },
//               "conditions": { "involved": { "$or": [ { "assigned-to": "$userEmployee" }, { "reporter": "$userEmployee" } ] },
//                               "lead":     { "exists": { "model": "example.member", "match": { "work-space": "work-space" }, "employee": "employee", "where": { "role": "Lead" } } } } }
// A gate lets a row through when every part it names holds: the user holds its permission, the row fits its where, one of its named conditions (any) holds, and one of its anyOf
// entries lets the row through (another gate of this model by name, or { on, gate }: a gate of the model a lookup of this record points to, asked for that row).
// A where and a condition have the grammar of the row access rules (RecordRowAccess: field values, $user values, in, notIn, exists, $or, a path, activeEmployee).
// "values" is the gate of a create: it has no row yet, so its exists is matched on the posted values.
// Who names a gate: a record action ("gate": "edit"), a rank ("gate": "rank"), a flow (a transition's "gate", rows.gate) and a grid column ({ "name": "canEdit", "gate": "edit" }).
// All of them ask AllowsAsync / AllowedAsync, which read the same SQL (Sql): one code path. Order in an action: the row is found under row access (else not found), then the gate
// (else its message, by default the engine's "You may not do this."). A model without gates, and an action that names none, work as before.

/// <summary>An entry of a gate's <c>anyOf</c>: another gate of the model (<see cref="On"/> null), or a gate of the model the lookup <see cref="On"/> points to.</summary>
public sealed record GateRef(string? On, string Gate);

public sealed record RecordGate(string Name, string? Permission, JsonObject? Where, IReadOnlyList<string> Any, IReadOnlyList<GateRef> AnyOf, JsonNode? Message, JsonObject? Values)
{
    /// <summary>SCRUM-1250 (ERP round 1): <c>"roles": [ ... ]</c>, the user is in one of these roles (as the roles of a row access rule); empty = not asked.</summary>
    public IReadOnlyList<string> Roles { get; init; } = [];
}

public sealed record RecordGateSet(IReadOnlyDictionary<string, RecordGate> Gates, IReadOnlyDictionary<string, JsonObject> Conditions);

public static class RecordGates
{
    public const int MaxGates = 20;
    public const int MaxAny = 6;
    private const int MaxDepth = 3;
    private static readonly CatalogInputs GateProperties = CatalogInputs.Of("gate");

    public static readonly TranslatableText Forbidden = TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید."));

    private static bool IsName(string? name) => name is { Length: > 0 and <= 40 } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>The gates and conditions of a model; null when it names none. An entry that does not validate is left out (a draft that does not validate is never read).</summary>
    public static RecordGateSet? Parse(JsonNode? gates, JsonNode? conditions)
    {
        if (gates is not JsonObject g || g.Count == 0) return null;
        var named = (conditions as JsonObject ?? []).Where(c => IsName(c.Key) && c.Value is JsonObject { Count: > 0 }).ToDictionary(c => c.Key, c => (JsonObject)c.Value!.DeepClone(), StringComparer.Ordinal);
        var parsed = new Dictionary<string, RecordGate>(StringComparer.Ordinal);
        foreach (var (name, node) in g)
        {
            if (!IsName(name) || node is not JsonObject o) continue;
            var anyOf = (o["anyOf"] as JsonArray ?? []).Select(a => a is JsonObject r ? new GateRef(EntityJson.Str(r["on"]), EntityJson.Str(r["gate"]) ?? "") : new GateRef(null, EntityJson.Str(a) ?? "")).ToList();
            parsed[name] = new RecordGate(name, EntityJson.Str(o["permission"]), o["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null, EntityJson.Names(o["any"]).ToList(), anyOf,
                o["message"]?.DeepClone(), o["values"] is JsonObject v ? (JsonObject)v.DeepClone() : null) { Roles = EntityJson.Names(o["roles"]).ToList() };
        }
        return new RecordGateSet(parsed, named);
    }

    /// <summary>The definition check of a model's <c>gates</c> and <c>conditions</c> against its fields.</summary>
    public static void Validate(JsonNode? gates, JsonNode? conditions, RecordType type, List<DefinitionFieldError> errors)
    {
        var conditionNames = new HashSet<string>(StringComparer.Ordinal);
        if (conditions is not null) ValidateConditions(conditions, gates, type, conditionNames, errors);
        if (gates is null) return;
        if (gates is not JsonObject g || g.Count is 0 or > MaxGates) { errors.Add(new("/gates", "wrong-type", "Def_Err_Type", $"gates is an object of 1 to {MaxGates} named gates {{ permission, roles, where, any, anyOf, message, values }}.")); return; }
        foreach (var (name, node) in g) ValidateGate(name, node, g, conditionNames, type, errors);
    }

    private static void ValidateConditions(JsonNode conditions, JsonNode? gates, RecordType type, HashSet<string> conditionNames, List<DefinitionFieldError> errors)
    {
        if (conditions is not JsonObject c || c.Count is 0 or > MaxGates) errors.Add(new("/conditions", "wrong-type", "Def_Err_Type", $"conditions is an object of 1 to {MaxGates} named wheres."));
        else
            foreach (var (name, where) in c)
            {
                if (!IsName(name)) errors.Add(new($"/conditions/{name}", "invalid-name", "Def_Err_Key", "A condition name starts with a letter and has letters, digits and dashes (at most 40)."));
                conditionNames.Add(name);
                RecordRowAccess.ValidateWhere(where, type, $"/conditions/{name}", errors);
            }
        if (gates is null) errors.Add(new("/conditions", "unused", "Def_Err_Type", "conditions are read by gates; the model has none."));
    }

    private static void ValidateGate(string name, JsonNode? node, JsonObject g, HashSet<string> conditionNames, RecordType type, List<DefinitionFieldError> errors)
    {
        var at = $"/gates/{name}";
        if (!IsName(name)) errors.Add(new(at, "invalid-name", "Def_Err_Key", "A gate name starts with a letter and has letters, digits and dashes (at most 40)."));
        if (node is not JsonObject o || o.Count == 0) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A gate is { permission, roles, where, any, anyOf, message, values }.")); return; }
        foreach (var p in o) if (!GateProperties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a gate."));
        if (o["permission"] is { } permission && (EntityJson.Str(permission) is not { } pn || !RecordSql.Permission.IsMatch(pn)))
            errors.Add(new($"{at}/permission", "wrong-type", "Def_Err_Type", "permission is a permission name (Module.Action)."));
        if (o["roles"] is { } gateRoles && (gateRoles is not JsonArray roleList || roleList.Count is 0 or > MaxGates || roleList.Any(r => string.IsNullOrWhiteSpace(EntityJson.Str(r)))))
            errors.Add(new($"{at}/roles", "wrong-type", "Def_Err_Type", "roles is a list of role names: the user is in one of them."));
        if (o["where"] is { } where) RecordRowAccess.ValidateWhere(where, type, $"{at}/where", errors);
        if (o["message"] is { } message) DataSourceDefinitionKind.CheckLabel(message, $"{at}/message", errors);
        if (o["any"] is { } any)
        {
            if (any is not JsonArray list || list.Count is 0 or > MaxAny) errors.Add(new($"{at}/any", "wrong-type", "Def_Err_Type", $"any is a list of 1 to {MaxAny} names of conditions."));
            else foreach (var n in list.Select(EntityJson.Str).Where(n => n is null || !conditionNames.Contains(n)))
                errors.Add(new($"{at}/any", "unknown-condition", "Def_Err_UnknownField", $"'{n}' is not a condition of the model."));
        }
        if (o["anyOf"] is { } anyOf) ValidateAnyOf(anyOf, name, g, type, $"{at}/anyOf", errors);
        if (o["values"] is { } values)
        {
            // a create gate: memberships matched on the posted values (no row yet), so it takes exists and $or of exists only, and no row parts
            if (values is not JsonObject v || !ValuesShape(v)) errors.Add(new($"{at}/values", "wrong-type", "Def_Err_Type", "values is { exists } or { \"$or\": [ { exists }, ... ] }: memberships matched on the posted values."));
            else if (WithoutBlank(v) is { } checkedShape) RecordRowAccess.ValidateWhere(checkedShape, type, $"{at}/values", errors);
            if (values is JsonObject vb) foreach (var blankName in BlankNames(vb).Where(n => RecordFields.Of(type, n) is null)) errors.Add(new($"{at}/values", "unknown-field", "Def_Err_UnknownField", $"blank '{blankName}' is not a field of the model."));
            if (o["where"] is not null || o["any"] is not null || o["anyOf"] is JsonArray anyEntries && anyEntries.Any(a => a is not JsonObject)) errors.Add(new($"{at}/values", "overlap", "Def_Err_Type", "A gate with values is the gate of a create: it has no where or any (there is no row yet), and its anyOf entries are { on, gate } only."));
        }
    }

    private static void ValidateAnyOf(JsonNode anyOf, string name, JsonObject g, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (anyOf is not JsonArray list || list.Count is 0 or > MaxAny) { errors.Add(new(at, "wrong-type", "Def_Err_Type", $"anyOf is a list of 1 to {MaxAny} gates: a name, or {{ on, gate }}.")); return; }
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is JsonObject r)
            {
                if (r.Count != 2 || !IsName(EntityJson.Str(r["gate"])) || RecordFields.Of(type, EntityJson.Str(r["on"])) is not { Type: "lookup", Target: { } target } || !Slug.TryParseKey(SlugKinds.Model, target, out _, out _, out _))
                    errors.Add(new($"{at}/{i}", "wrong-type", "Def_Err_Type", "An entry is { on, gate }: a lookup of this record to a model, and a gate of that model."));
            }
            else if (EntityJson.Str(list[i]) is not { } other || other == name || g[other] is not JsonObject)
                errors.Add(new($"{at}/{i}", "unknown-gate", "Def_Err_UnknownField", "An entry names another gate of the model, or is { on, gate }."));
        }
    }

    /// <summary>SCRUM-1250 (wave 2): <c>{ "blank": "field" }</c> is a branch of a create gate that holds when the posted value of the field is empty (a record without the scope the other branches name).</summary>
    public const string Blank = "blank";

    private static IEnumerable<string> BlankNames(JsonObject v)
        => (EntityJson.Str(v[Blank]) is { } own ? [own] : Enumerable.Empty<string>())
            .Concat(v[RecordRowAccess.Or] is JsonArray branches ? branches.OfType<JsonObject>().SelectMany(BlankNames) : []);

    /// <summary>The shape without its blank branches, for the row-access check of the rest; null when nothing else is left.</summary>
    private static JsonObject? WithoutBlank(JsonObject v)
    {
        if (v[Blank] is not null) return null;
        if (v[RecordRowAccess.Or] is not JsonArray branches) return v;
        var rest = new JsonArray(branches.OfType<JsonObject>().Select(WithoutBlank).OfType<JsonObject>().Select(b => (JsonNode)b.DeepClone()).ToArray());
        return rest.Count == 0 ? null : rest.Count == 1 ? (JsonObject)rest[0]!.DeepClone() : new JsonObject { [RecordRowAccess.Or] = rest };
    }

    private static bool ValuesShape(JsonObject v)
        => v.Count == 1 && (v[Blank] is JsonValue || v[RecordRowAccess.Exists] is JsonObject
                            || v[RecordRowAccess.Or] is JsonArray branches && branches.All(b => b is JsonObject o && ValuesShape(o)));

    // ---------- what the bind of a type reads (RecordRowAccess.BindRulesAsync) ----------

    /// <summary>Every where of the model's gates and conditions.</summary>
    public static IEnumerable<JsonObject?> Wheres(RecordType type)
        => type.Gates is not { } set ? [] : set.Gates.Values.SelectMany(g => new[] { g.Where, g.Values }).Concat(set.Conditions.Values);

    public static IEnumerable<string?> Permissions(RecordType type) => type.Gates?.Gates.Values.Select(g => g.Permission) ?? [];

    /// <summary>SCRUM-1250 (ERP round 1): whether a gate of the model asks a role (the bind then carries the reader's roles).</summary>
    public static bool AsksRoles(RecordType type) => type.Gates?.Gates.Values.Any(g => g.Roles.Count > 0) == true;

    private static bool RolesHold(RecordType type, RecordGate gate) => gate.Roles.Count == 0 || type.RowBound?.Roles.Any(r => gate.Roles.Contains(r, StringComparer.Ordinal)) == true;

    /// <summary>The lookups whose target models the gates ask (<c>on</c>).</summary>
    public static IEnumerable<string> Lookups(RecordType type) => type.Gates?.Gates.Values.SelectMany(g => g.AnyOf).Select(a => a.On).OfType<string>() ?? [];

    // ---------- the SQL ----------

    /// <summary>
    /// The condition "the gate <paramref name="gateName"/> lets this row through" on the rows of <paramref name="type"/> (bound to the reader: <see cref="RecordRowAccess.BindAsync"/>).
    /// An unknown gate, a permission the user does not hold or an unbound target lets no row through (fail closed). Pure, so it is tested without a database.
    /// </summary>
    public static string Sql(RecordType type, string gateName, string? userName, Func<object?, string> param, int depth = 0)
    {
        if (depth > MaxDepth || type.Gates is not { } set || !set.Gates.TryGetValue(gateName, out var gate) || gate.Values is not null) return "1 = 0";
        if (gate.Permission is { } permission && type.RowBound?.Permissions.Contains(permission) != true) return "1 = 0";
        if (!RolesHold(type, gate)) return "1 = 0";
        var all = new List<string>();
        if (gate.Where is { Count: > 0 } where) all.Add(RecordRowAccess.WhereCondition(type, where, userName, param));
        if (gate.Any.Count > 0)
            all.Add("(" + string.Join(" OR ", gate.Any.Select(n => set.Conditions.TryGetValue(n, out var condition) ? RecordRowAccess.WhereCondition(type, condition, userName, param) : "1 = 0")) + ")");
        if (gate.AnyOf.Count > 0)
            all.Add("(" + string.Join(" OR ", gate.AnyOf.Select(r =>
            {
                if (r.On is null) return r.Gate == gateName ? "1 = 0" : Sql(type, r.Gate, userName, param, depth + 1);
                if (type.Field(r.On) is not { Type: "lookup", Target: { } targetKey } || type.RowBound?.Targets.GetValueOrDefault(targetKey) is not { } target || target.Key == type.Key) return "1 = 0";
                return $"{RecordSql.Column(type, r.On)} IN (SELECT {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {Sql(target, r.Gate, userName, param, depth + 1)})";
            })) + ")");
        return all.Count == 0 ? "1 = 1" : string.Join(" AND ", all);
    }

    /// <summary>
    /// The condition of a create gate (<c>values</c>) for the posted <paramref name="values"/> (record field to converted value): each exists is matched on the posted value of its
    /// own-side field; a missing value lets nothing through. No FROM: the caller asks <c>SELECT CASE WHEN {condition} THEN 1 ELSE 0 END</c>.
    /// </summary>
    public static string ValuesSql(RecordType type, string gateName, IReadOnlyDictionary<string, object?> values, string? userName, Func<object?, string> param)
    {
        if (type.Gates is not { } set || !set.Gates.TryGetValue(gateName, out var gate)) return "1 = 0";
        if (gate.Permission is { } permission && type.RowBound?.Permissions.Contains(permission) != true) return "1 = 0";
        if (!RolesHold(type, gate)) return "1 = 0";
        // SCRUM-1250 (wave 2): a gate that names a permission and nothing about a row is the gate of a create too (who holds the permission may add a row)
        if (gate.Values is null && gate.Permission is not null && gate.Where is null && gate.Any.Count == 0 && gate.AnyOf.Count == 0) return "1 = 1";
        if (gate.Values is null && !(gate.AnyOf.Count > 0 && gate.Where is null && gate.Any.Count == 0)) return "1 = 0";
        string OnPosted(GateRef r)   // SCRUM-1250 (wave 2d): { on, gate } of a create gate: the row the posted lookup points to passes that gate of its model
        {
            if (r.On is null || type.Field(r.On) is not { Type: "lookup", Target: { } targetKey } || type.RowBound?.Targets.GetValueOrDefault(targetKey) is not { } target || target.Key == type.Key) return "1 = 0";
            var posted = values.GetValueOrDefault(r.On);
            if (posted is null or "") return "1 = 0";
            return $"{param(posted)} IN (SELECT {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {Sql(target, r.Gate, userName, param, 1)})";
        }
        string Of(JsonObject v)
            => v[Blank] is JsonValue blank ? (values.GetValueOrDefault(EntityJson.Str(blank) ?? "") is null or "" ? "1 = 1" : "1 = 0")
            : v[RecordRowAccess.Exists] is JsonObject exists
                ? RecordRowAccess.ExistsCondition(type, exists, userName, param, own => values.GetValueOrDefault(own) is { } value and not "" ? param(value) : null)
                : v[RecordRowAccess.Or] is JsonArray { Count: > 0 } branches ? "(" + string.Join(" OR ", branches.OfType<JsonObject>().Select(Of)) + ")" : "1 = 0";
        var parts = new List<string>();
        if (gate.Values is { } shape) parts.Add(Of(shape));
        if (gate.AnyOf.Count > 0) parts.Add("(" + string.Join(" OR ", gate.AnyOf.Select(OnPosted)) + ")");
        return string.Join(" AND ", parts);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2 audit): whether the gate can let any row through for the user, no row read: false when it names a permission the user does not hold, or when every alternative of its
    /// <c>anyOf</c> is false in turn (fail closed). A row condition (<c>where</c>, <c>any</c>) cannot be told without a row, so it counts as possible. Pure: the answer of a control that is shown or hidden.
    /// </summary>
    public static bool Possible(RecordType type, string gateName, int depth = 0)
    {
        if (depth > MaxDepth || type.Gates is not { } set || !set.Gates.TryGetValue(gateName, out var gate)) return false;
        if (gate.Permission is { } permission && type.RowBound?.Permissions.Contains(permission) != true) return false;
        if (gate.AnyOf.Count == 0) return true;
        return gate.AnyOf.Any(r =>
        {
            if (r.On is null) return r.Gate != gateName && Possible(type, r.Gate, depth + 1);
            return type.Field(r.On) is { Type: "lookup", Target: { } targetKey } && type.RowBound?.Targets.GetValueOrDefault(targetKey) is { } target && target.Key != type.Key && Possible(target, r.Gate, depth + 1);
        });
    }

    /// <summary>The refusal text of a gate: its <c>message</c>, else the engine's "You may not do this.".</summary>
    public static TranslatableText MessageOf(RecordType type, string gateName)
        => type.Gates?.Gates.GetValueOrDefault(gateName)?.Message?.Deserialize<TranslatableText>(PemsJson.Options) ?? Forbidden;

    // ---------- the questions ----------

    private static async Task<RecordType> BoundAsync(IServiceProvider services, RecordType type, IReadOnlyCollection<string> roles, CancellationToken ct)
        => type.RowBound is not null ? type : await RecordRowAccess.BindAsync(services, type, roles, ct);

    /// <summary>Whether the gate lets the row <paramref name="id"/> through for the user.</summary>
    internal static async Task<bool> AllowsAsync(IServiceProvider services, PEMSDbContext db, RecordType type, string gateName, int id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
        => (await AllowedAsync(services, db, type, gateName, [id], roles, userName, ct)).Contains(id);

    /// <summary>The rows of <paramref name="ids"/> the gate lets through for the user (the answer of a grid's gate column, and of <see cref="AllowsAsync"/>).</summary>
    internal static async Task<IReadOnlySet<int>> AllowedAsync(IServiceProvider services, PEMSDbContext db, RecordType type, string gateName, IReadOnlyCollection<int> ids, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        var allowed = new HashSet<int>();
        if (ids.Count == 0) return allowed;
        type = await BoundAsync(services, type, roles, ct);
        var parameters = new List<object?>();
        string Param(object? v) { parameters.Add(v); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
        var condition = Sql(type, gateName, userName, Param);
        if (condition == "1 = 0") return allowed;
        var key = RecordSql.Sys(type, "id");
        var sql = $"SELECT {key} FROM {RecordSql.Quoted(type.Key)} WHERE {key} IN ({string.Join(", ", ids.Distinct().Select(i => i.ToString(CultureInfo.InvariantCulture)))}) AND {condition};";
        foreach (var row in await RecordDb.RowsAsync(db, sql, parameters, ["id"], ct))
            if (RecordLookups.Id(row["id"]) is { } id) allowed.Add(id);
        return allowed;
    }

    /// <summary>Whether a create gate lets the posted values through for the user.</summary>
    internal static async Task<bool> AllowsValuesAsync(IServiceProvider services, PEMSDbContext db, RecordType type, string gateName, IReadOnlyDictionary<string, object?> values, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        type = await BoundAsync(services, type, roles, ct);
        var parameters = new List<object?>();
        string Param(object? v) { parameters.Add(v); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
        var condition = ValuesSql(type, gateName, values, userName, Param);
        return condition != "1 = 0" && Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT CASE WHEN {condition} THEN 1 ELSE 0 END;", parameters, ct), CultureInfo.InvariantCulture) == 1;
    }

    /// <summary>The definition check of an action's <c>gate</c> parameter (a name; the model is checked at the run: an unknown gate lets nothing through).</summary>
    public static void CheckParameter(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["gate"] is { } gate && !IsName(EntityJson.Str(gate))) errors.Add(new("/gate", "wrong-type", "Def_Err_Type", "gate is the name of a gate of the model (access.gates)."));
    }

    /// <summary>The gate an action names (<c>"gate"</c>) for the row <paramref name="id"/>: null when it names none or the gate lets the row through, else the gate's refusal.</summary>
    internal static async Task<ActionOutcome?> RefusalAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, int id, ActionInvocation invocation, CancellationToken ct)
        => EntityJson.Str(parameters?["gate"]) is not { } gate || await AllowsAsync(services, db, type, gate, id, invocation.Roles, invocation.UserName, ct)
            ? null
            : ActionOutcome.Refused(MessageOf(type, gate));

    /// <summary>The gate a create names (<c>"gate"</c>) for the values it is about to write: null when it names none or the gate lets them through, else the gate's refusal.</summary>
    internal static async Task<ActionOutcome?> RefusalAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> values, ActionInvocation invocation,
        CancellationToken ct)
        => EntityJson.Str(parameters?["gate"]) is not { } gate || await AllowsValuesAsync(services, db, type, gate, values, invocation.Roles, invocation.UserName, ct)
            ? null
            : ActionOutcome.Refused(MessageOf(type, gate));
}
