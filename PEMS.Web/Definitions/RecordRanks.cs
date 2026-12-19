using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1295 (E2 IB3a, umbrella SCRUM-1250): the rank of a model's rows, the generic form of the task backlog's order (TaskManagerService.MoveRankAsync, ReorderAsync, SetSprintAsync; the
// lead-only gate TaskAccess.CanRank). A decimal field declares
//   { "slug": "rank", "type": "decimal",
//     "rank": { "scope": ["work-space", "sprint"], "active": "is-active",
//               "gate": { "exists": { "model": "tasks.work-space-member", "match": { "work-space": "work-space" }, "user": "employee", "where": { "role": "Lead" } } },
//               "scopeTargets": { "sprint": { "where": { "state": { "not": "Closed" } }, "same": "work-space", "message": { "fa": "...", "en": "..." } } } } }
// - scope: the fields whose values split the rows into separate lists (no scope: the whole model is one list). Only the active rows of a list are ranked against each other.
// - gate: A10's exists membership (with the optional where of the A10 hook), asked for the row's scope; the edit permission is always checked first, and without a gate it alone decides.
// - scopeTargets: a scope field whose value may be changed (set-scope) names what the target row must be: match "where" and have the same "same" value as the ranked row.
// RecordRanks is the pure core (decisions over rows the caller loaded). SCRUM-1294 (IB3b): the handlers rank.up, rank.down, rank.reorder and rank.set-scope below load the rows, ask
// the gate (A10's exists through RecordRowAccess.ExistsCondition) and write; they are registered in EngineRegistrations.Components.cs. The field property's parse is A13's.

/// <summary>One row of a ranked list: its id, rank, whether it is active, and its scope key (<see cref="RecordRanks.ScopeOf(object?[])"/>).</summary>
public sealed record RankedRow(int Id, decimal Rank, bool Active, string Scope);

/// <summary>A rank to write: the row <see cref="Id"/> gets <see cref="Rank"/>.</summary>
public sealed record RankWrite(int Id, decimal Rank);

/// <summary>A refusal: a stable code, the message key of the task backlog it replaces (parity), and the text in fa and en.</summary>
public sealed record RankRefusal(string Code, string MessageKey, TranslatableText Message);

/// <summary>The answer of a rank operation: a refusal, or the ranks to write (empty when nothing changes, which is an OK answer).</summary>
public sealed record RankOutcome(RankRefusal? Refusal, IReadOnlyList<RankWrite> Writes)
{
    public bool Ok => Refusal is null;

    /// <summary>The languages of fa and en the refusal's message lacks (none for an OK answer).</summary>
    public IReadOnlyList<string> MissingLanguages() => Refusal?.Message.MissingLanguages(["fa", "en"]) ?? [];
}

/// <summary>What a scope field's target row must be: match <see cref="Where"/> and share the <see cref="Same"/> field's value with the ranked row.</summary>
public sealed record RankTarget(JsonObject? Where, string? Same, TranslatableText? Message);

/// <summary>The parsed <c>rank</c> property of a decimal field.</summary>
public sealed record RankSpec(IReadOnlyList<string> Scope, string? Active, JsonObject? Gate, IReadOnlyDictionary<string, RankTarget> Targets)
{
    /// <summary>SCRUM-1250 (wave 2, P19): the model's named row gate the rank asks (<c>"gate": "rank"</c>) in place of an exists of its own; null = none.</summary>
    public string? GateName { get; init; }
}

public static class RecordRanks
{
    public const string StaleOrder = "stale-order";
    public const string InvalidScope = "invalid-scope";
    public const string NotAuthorized = "not-authorized";

    /// <summary>The most ids one reorder may carry (ReorderAsync's limit).</summary>
    public const int MaxReorder = 500;

    /// <summary>The step that pulls equal slots apart in a reorder, so the order is strict (ReorderAsync's 0.001).</summary>
    public const decimal Bump = 0.001m;

    public const int MaxScopeFields = 4;

    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "scope", "active", "gate", "scopeTargets" };
    private static readonly HashSet<string> TargetProperties = new(StringComparer.Ordinal) { "where", "same", "message" };
    private static readonly HashSet<string> WhereOperators = new(StringComparer.Ordinal) { "in", "notIn", "ne", "not" };

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static RankOutcome Refused(string code, string key, TranslatableText message) => new(new RankRefusal(code, key, message), []);

    private static RankOutcome Refused(string code) => code switch
    {
        StaleOrder => Refused(StaleOrder, "Tm_Err_StaleOrder", Msg("The list changed meanwhile. Reload and try again.", "فهرست در این فاصله تغییر کرده است. بارگذاری مجدد کنید و دوباره تلاش کنید.")),
        InvalidScope => Refused(InvalidScope, "Tm_Err_InvalidSprint", Msg("The chosen target is closed or belongs to another group.", "مقصد انتخاب‌شده بسته است یا به گروه دیگری تعلق دارد.")),
        _ => Refused(NotAuthorized, "Tm_Err_NotAuthorized", Msg("You are not allowed to do this.", "شما مجاز به انجام این کار نیستید.")),
    };

    private static readonly RankOutcome Unchanged = new(null, []);

    // ---------- the definition ----------

    /// <summary>The <c>rank</c> property of a valid field; null when the field has none.</summary>
    public static RankSpec? Parse(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        var scope = (o["scope"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToList();
        var targets = (o["scopeTargets"] as JsonObject ?? []).Where(t => t.Value is JsonObject).ToDictionary(t => t.Key, t =>
        {
            var target = (JsonObject)t.Value!;
            TranslatableText? message = null;
            try { message = target["message"] is JsonObject m ? m.Deserialize<TranslatableText>(PemsJson.Options) : null; } catch (JsonException) { }
            return new RankTarget(target["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null, EntityJson.Str(target["same"]), message);
        }, StringComparer.Ordinal);
        return new RankSpec(scope, EntityJson.Str(o["active"]), o["gate"] is JsonObject g ? (JsonObject)g.DeepClone() : null, targets) { GateName = EntityJson.Str(o["gate"]) };
    }

    /// <summary>
    /// The definition check of a <c>rank</c> property at <paramref name="at"/> against the field names of its model. The gate's <c>exists</c> is checked by the row access engine (A10)
    /// when it is bound; here it must be an object with <c>exists</c>.
    /// </summary>
    public static void Validate(JsonNode? node, IReadOnlyCollection<string> fields, string at, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "rank is { scope, active, gate, scopeTargets }.")); return; }
        foreach (var p in o) if (!Properties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of rank."));

        var scope = new List<string>();
        if (o["scope"] is { } scopeNode)
        {
            if (scopeNode is not JsonArray list || list.Count is 0 or > MaxScopeFields) errors.Add(new($"{at}/scope", "wrong-type", "Def_Err_Type", $"scope is a list of 1 to {MaxScopeFields} field names."));
            else
                for (var i = 0; i < list.Count; i++)
                {
                    var name = EntityJson.Str(list[i]);
                    if (name is null || !fields.Contains(name)) errors.Add(new($"{at}/scope/{i}", "unknown-field", "Def_Err_UnknownField", "A scope entry is a field of the model."));
                    else if (scope.Contains(name)) errors.Add(new($"{at}/scope/{i}", "duplicate", "Def_Err_Duplicate", "A scope field is named once."));
                    else scope.Add(name);
                }
        }
        if (o["active"] is { } active && (EntityJson.Str(active) is not { } activeName || !fields.Contains(activeName)))
            errors.Add(new($"{at}/active", "unknown-field", "Def_Err_UnknownField", "active is the field of the model that tells whether a row is active."));
        // SCRUM-1250 (wave 2, P19): or the name of a row gate of the model (access.gates)
        if (o["gate"] is { } gate && EntityJson.Str(gate) is not { Length: > 0 } && (gate is not JsonObject g || g.Count != 1 || g["exists"] is not JsonObject))
            errors.Add(new($"{at}/gate", "wrong-type", "Def_Err_Type", "gate is { exists: { model, match, user, where } } or the name of a gate of the model."));

        if (o["scopeTargets"] is not { } targetsNode) return;
        if (targetsNode is not JsonObject targets || targets.Count == 0) { errors.Add(new($"{at}/scopeTargets", "wrong-type", "Def_Err_Type", "scopeTargets is an object of scope fields, each { where, same, message }.")); return; }
        foreach (var (field, value) in targets)
        {
            var tat = $"{at}/scopeTargets/{field}";
            if (!scope.Contains(field)) errors.Add(new(tat, "unknown-field", "Def_Err_UnknownField", "A scope target is one of the scope fields."));
            if (value is not JsonObject t) { errors.Add(new(tat, "wrong-type", "Def_Err_Type", "A scope target is { where, same, message }.")); continue; }
            foreach (var p in t) if (!TargetProperties.Contains(p.Key)) errors.Add(new($"{tat}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a scope target."));
            if (t["same"] is { } same && (EntityJson.Str(same) is not { } sameName || sameName == field || !scope.Contains(sameName)))
                errors.Add(new($"{tat}/same", "unknown-field", "Def_Err_UnknownField", "same is another scope field, whose value the target row shares with the ranked row."));
            if (t["where"] is { } whereNode)
            {
                if (whereNode is not JsonObject where) errors.Add(new($"{tat}/where", "wrong-type", "Def_Err_Type", "where is an object of field to value."));
                else
                    foreach (var (name, condition) in where)
                        if (condition is JsonArray || (condition is JsonObject ops && (ops.Count != 1 || !WhereOperators.Contains(ops.First().Key) || (ops.First().Key is "in" or "notIn" ? ops.First().Value is not JsonArray : ops.First().Value is JsonObject or JsonArray))))
                            errors.Add(new($"{tat}/where/{name}", "wrong-type", "Def_Err_Type", "A condition is a value, or one of { in: [...] }, { notIn: [...] }, { ne: value }, { not: value }."));
            }
            if (t["message"] is { } message)
            {
                if (message is not JsonObject) errors.Add(new($"{tat}/message", "wrong-type", "Def_Err_Type", "message is an object with fa and en."));
                else DataSourceDefinitionKind.CheckLabel(message, $"{tat}/message", errors);
            }
        }
    }

    // ---------- the gate ----------

    /// <summary>
    /// Whether the user may rank in a row's scope: the edit permission first, then, when the field has a gate, the membership answer for it (A10's exists, asked by the caller for the row's
    /// scope). <paramref name="member"/> is not asked without the edit permission or without a gate. The answer is the <c>mayRank</c> of the operations below.
    /// </summary>
    public static bool Gate(bool canWrite, RankSpec spec, Func<JsonObject, bool> member)
        => canWrite && (spec.Gate is null || member(spec.Gate));

    // ---------- scopes ----------

    /// <summary>The scope key of a row from its scope values, in the order of <see cref="RankSpec.Scope"/>; values that read the same (7 and "7") give the same key.</summary>
    public static string ScopeOf(params object?[] values) => string.Join('\u001f', values.Select(v => Text(v) ?? "\u0000"));

    /// <summary>The scope key of a row given by field name.</summary>
    public static string ScopeOf(RankSpec spec, IReadOnlyDictionary<string, object?> row)
        => ScopeOf(spec.Scope.Select(f => row.TryGetValue(f, out var v) ? v : null).ToArray());

    // ---------- the operations ----------

    /// <summary>Moves a row one place up in the active rows of its scope (ordered by rank, then id) and renumbers them 1..n. At the top, or for a row that is inactive or gone, nothing changes.</summary>
    public static RankOutcome Up(bool mayRank, IReadOnlyList<RankedRow> rows, int id) => Step(mayRank, rows, id, up: true);

    /// <summary>Moves a row one place down; see <see cref="Up"/>.</summary>
    public static RankOutcome Down(bool mayRank, IReadOnlyList<RankedRow> rows, int id) => Step(mayRank, rows, id, up: false);

    private static RankOutcome Step(bool mayRank, IReadOnlyList<RankedRow> rows, int id, bool up)
    {
        if (!mayRank) return Refused(NotAuthorized);
        if (rows.FirstOrDefault(r => r.Id == id) is not { } row) return Unchanged;
        var bucket = rows.Where(r => r.Active && r.Scope == row.Scope).OrderBy(r => r.Rank).ThenBy(r => r.Id).ToList();
        var index = bucket.FindIndex(r => r.Id == id);
        var target = up ? index - 1 : index + 1;
        if (index < 0 || target < 0 || target >= bucket.Count) return Unchanged;
        (bucket[index], bucket[target]) = (bucket[target], bucket[index]);
        return new RankOutcome(null, bucket.Select((r, i) => (Row: r, Rank: (decimal)(i + 1))).Where(x => x.Row.Rank != x.Rank).Select(x => new RankWrite(x.Row.Id, x.Rank)).ToList());
    }

    /// <summary>
    /// Puts the given rows in the given order inside their own slots: the rows not given (an inactive one, one the page did not show) keep their place. Equal slots are first pulled apart by
    /// <see cref="Bump"/>, so the order is strict. 1 to <see cref="MaxReorder"/> distinct ids, all active and of one scope (<paramref name="scope"/> when the caller names it), else the list is stale.
    /// </summary>
    public static RankOutcome Reorder(bool mayRank, IReadOnlyList<RankedRow> rows, IReadOnlyList<int> orderedIds, string? scope = null)
    {
        if (!mayRank) return Refused(NotAuthorized);
        if (orderedIds.Count is 0 or > MaxReorder || orderedIds.Distinct().Count() != orderedIds.Count) return Refused(StaleOrder);
        var byId = rows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var moved = orderedIds.Select(id => byId.GetValueOrDefault(id)).ToList();
        if (moved.Any(r => r is null)) return Refused(StaleOrder);
        var theScope = scope ?? moved[0]!.Scope;
        if (moved.Any(r => !r!.Active || r.Scope != theScope)) return Refused(StaleOrder);

        var slots = moved.Select(r => r!.Rank).Order().ToList();
        for (var i = 1; i < slots.Count; i++) if (slots[i] <= slots[i - 1]) slots[i] = slots[i - 1] + Bump;
        return new RankOutcome(null, moved.Select((r, i) => new RankWrite(r!.Id, slots[i])).Where((w, i) => w.Rank != moved[i]!.Rank).ToList());
    }

    /// <summary>The rank of a row that joins a scope (a new row, or one moved there): last, at the highest rank of the scope's rows (inactive ones included) plus 1; 1 in an empty scope.</summary>
    public static decimal Place(IReadOnlyList<RankedRow> rows, string scope)
        => (rows.Where(r => r.Scope == scope).Select(r => (decimal?)r.Rank).Max() ?? 0m) + 1;

    /// <summary>
    /// Moves a row to another scope (set-scope; the bulk change uses it per row). In SetSprintAsync's order: the gate and an active row (else not authorized), then the target
    /// (<paramref name="targetHolds"/>, from <see cref="TargetHolds"/>; else invalid scope, with the target's own message when it has one), then the same scope is a no-op; otherwise the row
    /// goes last in the new scope (<see cref="Place"/>). The caller writes the new scope value with the rank.
    /// </summary>
    public static RankOutcome MoveScope(bool mayRank, IReadOnlyList<RankedRow> rows, int id, string scope, bool targetHolds, RankTarget? target = null)
    {
        if (!mayRank || rows.FirstOrDefault(r => r.Id == id) is not { Active: true } row) return Refused(NotAuthorized);
        if (!targetHolds) return target?.Message is { IsEmpty: false } own ? Refused(InvalidScope, "Tm_Err_InvalidSprint", own) : Refused(InvalidScope);
        if (row.Scope == scope) return Unchanged;
        return new RankOutcome(null, [new RankWrite(id, Place(rows.Where(r => r.Id != id).ToList(), scope))]);
    }

    /// <summary>
    /// Whether a scope move may go to a target: true when the new value is empty (no target row, the backlog) or the field has no target rule; otherwise the target row must exist, match the
    /// rule's where and have the same value of its "same" field as the ranked row.
    /// </summary>
    public static bool TargetHolds(RankTarget? target, object? targetValue, IReadOnlyDictionary<string, object?>? targetRow, IReadOnlyDictionary<string, object?> rankedRow)
    {
        if (string.IsNullOrEmpty(Text(targetValue)) || target is null) return true;
        if (targetRow is null) return false;
        if (target.Where is { } where && !Matches(where, targetRow)) return false;
        return target.Same is not { } same || Same(targetRow.GetValueOrDefault(same), rankedRow.GetValueOrDefault(same));
    }

    /// <summary>Whether a row matches a where: field to value, or { in }, { notIn }, { ne } or { not } (the last two are the same).</summary>
    public static bool Matches(JsonObject where, IReadOnlyDictionary<string, object?> row)
    {
        foreach (var (name, condition) in where)
        {
            var value = row.GetValueOrDefault(name);
            var holds = condition is JsonObject ops && ops.Count == 1
                ? ops.First() switch
                {
                    { Key: "in", Value: JsonArray list } => list.Any(v => Same(value, v)),
                    { Key: "notIn", Value: JsonArray list } => !list.Any(v => Same(value, v)),
                    { Key: "ne" or "not" } op => !Same(value, op.Value),
                    _ => false,
                }
                : Same(value, condition);
            if (!holds) return false;
        }
        return true;
    }

    private static bool Same(object? a, object? b)
    {
        var (x, y) = (Text(a), Text(b));
        if (x is null || y is null) return x is null && y is null;
        if (decimal.TryParse(x, NumberStyles.Number, CultureInfo.InvariantCulture, out var dx) && decimal.TryParse(y, NumberStyles.Number, CultureInfo.InvariantCulture, out var dy)) return dx == dy;
        return string.Equals(x, y, StringComparison.Ordinal);
    }

    private static string? Text(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "true" : "false",
        JsonValue v => v.GetValueKind() switch
        {
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.Null => null,
            _ => v.ToJsonString(),
        },
        JsonElement e => e.ValueKind switch
        {
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => e.GetRawText(),
        },
        decimal d => d.ToString("G29", CultureInfo.InvariantCulture),   // 7.0 and 7 read the same
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}

/// <summary>
/// SCRUM-1294 (E2 IB3b): the base of the rank handlers (<c>{ "recordType": "m.x", "field": "rank" }</c>, the edit permission of the model as a record write): the row (gone or not
/// visible: "no longer exists"), then the gate in the row's scope (<see cref="RecordRanks.Gate"/>: the edit permission, checked before the run, and the field's <c>exists</c> membership asked
/// for that row), then the pure step, then the writes of the ranks in one transaction.
/// </summary>
public abstract class RankAction(IServiceScopeFactory scopes, string key) : RecordWriteAction(scopes, key)
{
    protected override string? PermissionOf(RecordType t) => t.EditPermission;
    protected override bool NeedsMap => false;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (!Slug.IsValid(EntityJson.Str(parameters?["field"]))) errors.Add(new("/field", "required", "Def_Err_Required", "field is the slug of the rank field (a decimal field with rank)."));
        return errors;
    }

    /// <summary>The rank field of the parameters and its rule, or null when the model has no such rank field (not set up).</summary>
    protected static (RecordField Field, RankSpec Spec)? RankOf(RecordType type, JsonObject p)
        => type.Fields.FirstOrDefault(f => f.Name == EntityJson.Str(p["field"])) is { Rank: { } spec } field ? (field, spec) : null;

    protected static ActionOutcome Refusal(RankRefusal refusal) => ActionOutcome.Refused(refusal.Message);

    private static string Column(RecordType type, string name) => RecordSql.Column(type, name);

    /// <summary>
    /// The rows of one or more scopes as ranked rows: those whose scope fields hold <paramref name="scopes"/>' values (each a row's scope values), plus the rows of <paramref name="ids"/>.
    /// </summary>
    protected static async Task<List<RankedRow>> RowsAsync(PEMSDbContext db, RecordType type, RecordField field, RankSpec spec, IEnumerable<IReadOnlyDictionary<string, object?>> scopeRows,
        IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var parameters = new List<object?>();
        string Param(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
        var any = new List<string>();
        foreach (var scope in scopeRows)
            any.Add(spec.Scope.Count == 0 ? "1 = 1" : "(" + string.Join(" AND ", spec.Scope.Select(s => scope.GetValueOrDefault(s) is null or "" ? Column(type, s) + " IS NULL" : $"{Column(type, s)} = {Param(scope[s])}")) + ")");
        foreach (var id in ids) any.Add($"{RecordSql.Sys(type, "id")} = {Param(id)}");
        if (any.Count == 0) return [];
        var names = new List<string> { "id", "rank", "active" };
        names.AddRange(spec.Scope);
        var active = spec.Active is { } a ? Column(type, a) : "1";
        var sql = $"SELECT {RecordSql.Sys(type, "id")}, {Column(type, field.Name)}, {active}{string.Concat(spec.Scope.Select(s => ", " + Column(type, s)))} FROM {RecordSql.Quoted(type.Key)} WHERE {string.Join(" OR ", any)};";
        var rows = await RecordDb.RowsAsync(db, sql, parameters, names, ct);
        return rows.Select(r => new RankedRow(Convert.ToInt32(r["id"], CultureInfo.InvariantCulture), r["rank"] is null ? 0m : Convert.ToDecimal(r["rank"], CultureInfo.InvariantCulture),
            r["active"] is null || Convert.ToBoolean(r["active"], CultureInfo.InvariantCulture), RecordRanks.ScopeOf(spec, r))).ToList();
    }

    /// <summary>
    /// The gate of the row <paramref name="id"/>'s scope: the edit permission was checked before the run; the field's <c>exists</c> membership is the A10 condition on that row (a member row
    /// that matches the row's scope, names the user and holds the where). Without a gate the edit permission alone decides.
    /// </summary>
    protected static async Task<bool> MayRankAsync(PEMSDbContext db, RecordType type, RankSpec spec, int id, string? userName, CancellationToken ct)
    {
        if (spec.Gate is null && spec.GateName is null) return true;
        var parameters = new List<object?> { id };
        string Param(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture); }
        // SCRUM-1250 (wave 2, P19): a named gate is the model's own gate SQL (the type is bound to the user by the action's gate), the same the actions and the grid columns ask
        var condition = spec.GateName is { } named ? RecordGates.Sql(type, named, userName, Param) : RecordRowAccess.ExistsCondition(type, spec.Gate!["exists"] as JsonObject, userName, Param);
        var count = await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Sys(type, "id")} = @p0 AND {condition};", parameters, ct);
        return spec.GateName is not null ? Convert.ToInt32(count, CultureInfo.InvariantCulture) > 0 : RecordRanks.Gate(true, spec, _ => Convert.ToInt32(count, CultureInfo.InvariantCulture) > 0);
    }

    /// <summary>The new ranks, in one transaction (with the stamps of the change).</summary>
    protected static async Task WriteAsync(PEMSDbContext db, RecordType type, RecordField field, IReadOnlyList<RankWrite> writes, string? userName, CancellationToken ct)
    {
        if (writes.Count == 0) return;
        await RecordTransaction.RunAsync(db, async () =>
        {
            foreach (var write in writes)
                await RecordAudit.UpdateAsync(db, type, $"{Column(type, field.Name)} = @p0{ModelAdoptions.Stamp(type, "@p1")}", $"{RecordSql.Sys(type, "id")} = @p2",   // SCRUM-1323 (G-WA)
                    [write.Rank, userName, write.Id], new Dictionary<string, object?>(StringComparer.Ordinal) { [field.Name] = write.Rank }, userName, ct);
            return true;
        }, _ => true, ct);
    }

    /// <summary>The row of the posted id, when it exists and the user may see it.</summary>
    protected static async Task<(int Id, Dictionary<string, object?> Row)?> VisibleAsync(PEMSDbContext db, RecordType type, ActionInvocation invocation, CancellationToken ct)
        => Id(invocation) is { } id && await RecordFields.RowAsync(db, type, id, ct) is { } row && await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)
            ? (id, row) : null;
}

/// <summary>SCRUM-1294 (IB3b): <c>rank.up</c>, one place up in the active rows of the row's scope (posts <c>{ id }</c>; MoveRankAsync).</summary>
public sealed class RankUpAction(IServiceScopeFactory scopes) : RankStepAction(scopes, HandlerKey, up: true)
{
    public const string HandlerKey = "rank.up";
}

/// <summary>SCRUM-1294 (IB3b): <c>rank.down</c>, one place down; see <see cref="RankUpAction"/>.</summary>
public sealed class RankDownAction(IServiceScopeFactory scopes) : RankStepAction(scopes, HandlerKey, up: false)
{
    public const string HandlerKey = "rank.down";
}

/// <summary>SCRUM-1294 (IB3b): the step of <see cref="RankUpAction"/> and <see cref="RankDownAction"/>.</summary>
public abstract class RankStepAction(IServiceScopeFactory scopes, string key, bool up) : RankAction(scopes, key)
{

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (RankOf(type, p) is not { } rank) return NotSetUp();
        var (field, spec) = rank;
        if (await VisibleAsync(db, type, invocation, ct) is not { } visible) return NotFound();
        var (id, row) = visible;
        var may = await MayRankAsync(db, type, spec, id, invocation.UserName, ct);
        var rows = may ? await RowsAsync(db, type, field, spec, [row], [], ct) : new List<RankedRow>();
        var outcome = up ? RecordRanks.Up(may, rows, id) : RecordRanks.Down(may, rows, id);
        if (outcome.Refusal is { } refused) return Refusal(refused);
        await WriteAsync(db, type, field, outcome.Writes, invocation.UserName, ct);
        return ActionOutcome.Done();
    }
}

/// <summary>SCRUM-1294 (IB3b): <c>rank.reorder</c>, the given rows in the given order inside their own slots (posts <c>{ ids: [..] }</c>, a JSON list or a comma list; ReorderAsync).</summary>
public sealed class RankReorderAction(IServiceScopeFactory scopes) : RankAction(scopes, HandlerKey)
{
    public const string HandlerKey = "rank.reorder";

    /// <summary>The posted ids in order; null when one is not a whole number above 0 (a stale list).</summary>
    public static IReadOnlyList<int>? Ids(string? posted)
    {
        var parts = (posted ?? "").Trim().TrimStart('[').TrimEnd(']').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var ids = new List<int>();
        foreach (var part in parts)
            if (int.TryParse(part.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0) ids.Add(id);
            else return null;
        return ids;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (RankOf(type, p) is not { } rank) return NotSetUp();
        var (field, spec) = rank;
        var ids = Ids(invocation.Values.GetValueOrDefault("ids"));
        if (ids is null || ids.Count is 0 or > RecordRanks.MaxReorder) return Refusal(RecordRanks.Reorder(true, [], []).Refusal!);   // stale, before any read
        // every given row must be one the user sees; one that is gone or hidden makes the list stale
        foreach (var id in ids.Distinct())
            if (!await RecordRowAccess.CanSeeAsync(db, type, id, invocation.Roles, invocation.UserName, ct)) return Refusal(RecordRanks.Reorder(true, [], []).Refusal!);
        var rows = await RowsAsync(db, type, field, spec, [], ids.Distinct().ToList(), ct);
        var may = await MayRankAsync(db, type, spec, ids[0], invocation.UserName, ct);   // the rows are of one scope (else stale): its gate is the first row's
        var outcome = RecordRanks.Reorder(may, rows, ids);
        if (outcome.Refusal is { } refused) return Refusal(refused);
        await WriteAsync(db, type, field, outcome.Writes, invocation.UserName, ct);
        return ActionOutcome.Done();
    }
}

/// <summary>
/// SCRUM-1294 (IB3b): <c>rank.set-scope</c>, a row moved to another value of a scope field (<c>{ "scope": "sprint" }</c>; posts <c>{ id, sprint }</c>; SetSprintAsync): the gate and an active row,
/// then the field's <c>scopeTargets</c> rule over the target row, then the same value is a no-op; otherwise the row goes last in the new scope, written through the record write
/// (<see cref="RecordWrites.UpdateAsync"/>: rules, rollups).
/// </summary>
public sealed class RankSetScopeAction(IServiceScopeFactory scopes) : RankAction(scopes, HandlerKey)
{
    public const string HandlerKey = "rank.set-scope";

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = base.ValidateParameters(parameters).ToList();
        if (!Slug.IsValid(EntityJson.Str(parameters?["scope"]))) errors.Add(new("/scope", "required", "Def_Err_Required", "scope is the slug of the scope field the row moves in (sprint)."));
        return errors;
    }

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        if (RankOf(type, p) is not { } rank || EntityJson.Str(p["scope"]) is not { } scopeName || !rank.Spec.Scope.Contains(scopeName)
            || RecordFields.Of(type, scopeName) is not { } scopeField) return NotSetUp();
        var (field, spec) = rank;
        if (await VisibleAsync(db, type, invocation, ct) is not { } visible) return NotFound();
        var (id, row) = visible;
        var posted = invocation.Values.GetValueOrDefault(scopeName);
        var value = string.IsNullOrWhiteSpace(posted) || posted == "0" ? null : RecordValues.Convert(scopeField, posted, invocation.UserName);
        if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(scopeName, Msg("The value is not valid.", "مقدار معتبر نیست."));
        var moved = new Dictionary<string, object?>(row, StringComparer.Ordinal) { [scopeName] = value };
        var may = await MayRankAsync(db, type, spec, id, invocation.UserName, ct);
        var target = spec.Targets.GetValueOrDefault(scopeName);
        Dictionary<string, object?>? targetRow = null;
        if (target is not null && value is not null && scopeField.Target is { } targetKey
            && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(targetKey, ct) is { } targetType && RecordLookups.Id(value) is { } targetId)
            targetRow = await RecordFields.RowAsync(db, targetType, targetId, ct);
        var rows = may ? await RowsAsync(db, type, field, spec, [moved], [id], ct) : new List<RankedRow>();
        var outcome = RecordRanks.MoveScope(may, rows, id, RecordRanks.ScopeOf(spec, moved), RecordRanks.TargetHolds(target, value, targetRow, row), target);
        if (outcome.Refusal is { } refused) return Refusal(refused);
        if (outcome.Writes.Count == 0) return ActionOutcome.Done();
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal) { [scopeName] = value, [field.Name] = outcome.Writes[0].Rank };
        return await RecordWrites.UpdateAsync(services, db, type, id, row, changes, invocation.UserName, ct, p) ?? ActionOutcome.Done();
    }
}
