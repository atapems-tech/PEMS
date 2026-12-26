using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1080: rules that people keep for themselves, applied to a record that reaches them (a flow effect; it names no module or model):
//   { "kind": "personal-rules", "model": "example.rule", "where": { "active": true },
//     "rules": { "owner": "owner",                                  the rule's field that holds the user id of its owner
//                "to": [ { "members": { ... } } ],                  whose rules run: the targets of a notify effect (RecordNotify)
//                "order": "sort-order",                             the order of one owner's rules (default: the id)
//                "when": "row.project == null or row.project == record.project",      over row (the rule), record, user and lookups; none = every rule
//                "lookups": { "tag": "apply-tag" },                 rows the rule's lookups point to: lookups.tag.*
//                "set": { "match-count": "row['match-count'] + 1" },                  written on the rule that matched
//                "then": [ effects ] } }                            create-record, update-records and notify, run as the owner; their "when" and values read row = the rule;
//                                                                   "subordinate": "refer-to" keeps an effect to an employee below the owner in the organization chart
// An owner's rules run only on a record the owner may read, with no more than what every user may see. The rules are a help, never a gate: a failure is logged, what they wrote is undone
// (a savepoint), and the step goes on.

public static class RecordPersonalRules
{
    public const string Kind = "personal-rules";
    public const int MaxThen = 6, MaxLookups = 4, MaxRules = 200;
    public static readonly string[] Roots = ["row", "record", "user", "lookups"];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("flow.effect.rules");
    private static readonly string[] ThenKinds = ["create-record", "update-records", "notify"];

    public static void Check(JsonObject effect, string at, List<DefinitionFieldError> errors, Action<JsonNode, string> effects)
    {
        if (!Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(effect["model"]), out _, out _, out _)) errors.Add(new(at + "/model", "required", "Def_Err_Required", "A personal-rules effect names the model of the rules as module.model (slugs)."));
        if (effect["where"] is { } where && where is not JsonObject) errors.Add(new(at + "/where", "wrong-type", "Def_Err_Type", "where is an object: a field of the rules to a value."));
        if (effect["rules"] is not JsonObject rules) { errors.Add(new(at + "/rules", "required", "Def_Err_Required", "rules is { owner, to, order, when, lookups, set, then }.")); return; }
        KindChecks.UnknownProperties(rules, at + "/rules", Properties, errors);
        if (!Slug.IsValid(KindChecks.Str(rules["owner"]))) errors.Add(new(at + "/rules/owner", "required", "Def_Err_Required", "owner is the field of a rule that holds the user id of its owner."));
        if (rules["order"] is { } order && !Slug.IsValid(KindChecks.Str(order))) errors.Add(new(at + "/rules/order", "invalid-name", "Def_Err_Key", "order is a field of a rule."));
        if (rules["to"] is null) errors.Add(new(at + "/rules/to", "required", "Def_Err_Required", "to names whose rules run (the targets of a notify effect)."));
        else RecordNotify.Check(new JsonObject { ["to"] = rules["to"]!.DeepClone() }, at + "/rules", errors);
        if (rules["when"] is { } when) CheckWhen(when, at + "/rules/when", errors);
        if (rules["lookups"] is { } lookups && !(lookups is JsonObject { Count: >= 1 and <= MaxLookups } named && named.All(l => RecordLookups.IsName(l.Key) && Slug.IsValid(KindChecks.Str(l.Value)))))
            errors.Add(new(at + "/rules/lookups", "wrong-type", "Def_Err_Type", $"lookups is an object of 1 to {MaxLookups} names, each a lookup field of a rule."));
        if (rules["set"] is { } set && set is not JsonObject { Count: > 0 }) errors.Add(new(at + "/rules/set", "wrong-type", "Def_Err_Type", "set is an object: a field of the rule to an expression."));
        if (rules["then"] is not JsonArray { Count: >= 1 and <= MaxThen } then) { errors.Add(new(at + "/rules/then", "required", "Def_Err_Required", $"then is a list of 1 to {MaxThen} effects.")); return; }
        for (var i = 0; i < then.Count; i++)
        {
            var e = $"{at}/rules/then/{i}";
            if (then[i] is not JsonObject one || !ThenKinds.Contains(KindChecks.Str(one["kind"]))) { errors.Add(new(e + "/kind", "unknown-kind", "Def_Err_Type", "kind is one of " + string.Join(", ", ThenKinds) + ".")); continue; }
            if (one["subordinate"] is { } below && !Slug.IsValid(KindChecks.Str(below))) errors.Add(new(e + "/subordinate", "invalid-name", "Def_Err_Key", "subordinate is the field of the rule that holds an employee."));
            if (one["when"] is { } only && KindChecks.Str(one["kind"]) != "notify") CheckWhen(only, e + "/when", errors);
        }
        effects(new JsonArray(then.OfType<JsonObject>().Select(t => { var copy = (JsonObject)t.DeepClone(); copy.Remove("subordinate"); if (KindChecks.Str(copy["kind"]) != "notify") copy.Remove("when"); return (JsonNode)copy; }).ToArray()), at + "/rules/then");
    }

    private static void CheckWhen(JsonNode when, string at, List<DefinitionFieldError> errors)
    {
        if (KindChecks.Str(when) is not { Length: > 0 and <= 4000 } source) errors.Add(new(at, "wrong-type", "Def_Err_Type", "when is an expression over row, record, user and lookups."));
        else if (!ExpressionCompiler.TryCompile(source, out _, out var error, Roots)) errors.Add(new(at, error!.Code, "Def_Err_Expression", error.Message));
    }

    /// <summary>Whether an expression over the rule, the record, the owner and the rule's looked-up rows holds (no expression: yes; SCRUM-1417: one that cannot be worked out throws).</summary>
    public static bool Holds(string? when, IReadOnlyDictionary<string, object?> rule, IReadOnlyDictionary<string, object?> record, FlowUser owner, IReadOnlyDictionary<string, object?> lookups, DateTime now)
    {
        if (when is null) return true;
        static Dictionary<string, object?> Shown(IReadOnlyDictionary<string, object?> row) => row.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal);
        return ExpressionCompiler.Compile(when, Roots).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
        { ["row"] = Shown(rule), ["record"] = Shown(record), ["user"] = owner.Root(), ["lookups"] = lookups }, now));
    }

    /// <summary>Runs the rules of everybody the record reaches. <paramref name="effect"/> runs one flow effect for a rule, as its owner.</summary>
    internal static Task RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> record, JsonObject spec, ActionInvocation invocation,
        Func<JsonObject, IReadOnlyDictionary<string, object?>, ActionInvocation, Task<ActionOutcome?>> effect, CancellationToken ct)
        => AloneAsync(services, db, $"the personal rules of {KindChecks.Str(spec["model"])} on {type.Key}", id, () => ApplyAsync(services, db, type, id, record, spec, invocation, effect, ct), ct);

    /// <summary>Runs <paramref name="work"/> so that its failure is logged and undone alone: the step, and (SCRUM-1417) the other rules, go on without it.</summary>
    public static async Task AloneAsync(IServiceProvider services, PEMSDbContext db, string what, int id, Func<Task> work, CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction;
        const string savepoint = "personalRules";
        try
        {
            if (transaction is not null) await transaction.CreateSavepointAsync(savepoint, ct);
            await work();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (e is ExpressionException broken) BrokenConditions.Log(services, broken, what, id);
            else services.GetService<ILoggerFactory>()?.CreateLogger("PEMS.Web.Definitions.RecordPersonalRules").LogError(e, "{What} {Id} failed; the step goes on without it.", what, id);
            if (transaction is not null) await transaction.RollbackToSavepointAsync(savepoint, ct);
        }
    }

    private static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlyDictionary<string, object?> record, JsonObject spec, ActionInvocation invocation,
        Func<JsonObject, IReadOnlyDictionary<string, object?>, ActionInvocation, Task<ActionOutcome?>> effect, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        if (spec["rules"] is not JsonObject rules || await registry.GetAsync(KindChecks.Str(spec["model"]), ct) is not { IsModel: true } ruleType || ruleType.Field(KindChecks.Str(rules["owner"])) is not { } owner) return;
        var people = await RecordNotify.FindAsync(services, db, type, id, record, (rules["to"] as JsonArray ?? []).OfType<JsonObject>(), ct);
        var bound = await RecordRowAccess.BindAsync(services, type, [], ct);
        foreach (var (personId, name) in people.DistinctBy(p => p.Id))
        {
            if (name is null) continue;
            var parameters = new List<object?>();
            var mine = new RecordFilter(ruleType, parameters);
            mine.Fixed(spec["where"] as JsonObject, name);
            mine.Add($"{RecordSql.Column(ruleType, owner.Name)} = {mine.Param(personId)}");
            var ruleId = RecordSql.Sys(ruleType, "id");
            var order = KindChecks.Str(rules["order"]) is { } by && ruleType.Field(by) is not null ? RecordSql.Column(ruleType, by) + ", " + ruleId : ruleId;
            var ids = (await RecordDb.RowsAsync(db, $"SELECT TOP ({MaxRules}) {ruleId} FROM {RecordSql.Quoted(ruleType.Key)}{mine.Sql} ORDER BY {order};", parameters, ["id"], ct)).Select(r => RecordLookups.Id(r["id"])).OfType<int>().ToList();
            if (ids.Count == 0) continue;

            // what the owner may not see is not touched by the owner's rules
            var seenBy = new List<object?>();
            var seen = new RecordFilter(bound, seenBy);
            RecordRowAccess.Apply(seen, bound, [], name);
            seen.Add($"{RecordSql.Sys(type, "id")} = {seen.Param(id)}");
            if (Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)}{seen.Sql};", seenBy, ct), System.Globalization.CultureInfo.InvariantCulture) == 0) continue;

            var person = await FlowUser.WithNameAsync(db, await FlowUser.OfAsync(db, name, [], ct), ct);
            IReadOnlySet<int>? staff = null;
            var asOwner = invocation with { UserName = name, Roles = [] };
            async Task<IReadOnlySet<int>> BelowAsync() => staff ??= person.Employee is { } boss && services.GetService<PEMS.Application.Organization.IOrganizationSubordinateResolver>() is { } chart ? (await chart.GetSubordinatesAsync(boss, ct: ct)).Select(s => s.EmployeeId).ToHashSet() : [];
            foreach (var one in ids)
                await AloneAsync(services, db, $"the personal rule {one} of {ruleType.Key} on {type.Key}", id, () => OneAsync(services, db, registry, type, ruleType, one, record, rules, person, name, BelowAsync, effect, asOwner, ct), ct);
        }
    }

    /// <summary>One rule of one person: when it holds, its effects run as its owner and its own values are written.</summary>
    private static async Task OneAsync(IServiceProvider services, PEMSDbContext db, RecordTypeRegistry registry, RecordType type, RecordType ruleType, int one, IReadOnlyDictionary<string, object?> record, JsonObject rules,
        FlowUser person, string name, Func<Task<IReadOnlySet<int>>> below, Func<JsonObject, IReadOnlyDictionary<string, object?>, ActionInvocation, Task<ActionOutcome?>> effect, ActionInvocation asOwner, CancellationToken ct)
    {
        if (await RecordFields.RowAsync(db, ruleType, one, ct) is not { } rule) return;
        var lookups = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (alias, field) in rules["lookups"] as JsonObject ?? [])
            lookups[alias] = ruleType.Field(KindChecks.Str(field))?.Target is { } target && await registry.GetAsync(target, ct) is { } targetType && RecordLookups.Id(rule.GetValueOrDefault(KindChecks.Str(field)!)) is { } targetId
                ? (await RecordFields.RowAsync(db, targetType, targetId, ct))?.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal) : null;
        if (!Holds(KindChecks.Str(rules["when"]), rule, record, person, lookups, DateTime.Now)) return;
        foreach (var then in (rules["then"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var notify = KindChecks.Str(then["kind"]) == "notify";
            if (!notify && !Holds(KindChecks.Str(then["when"]), rule, record, person, lookups, DateTime.Now)) continue;
            if (KindChecks.Str(then["subordinate"]) is { } employeeField)
            {
                if (RecordLookups.Id(rule.GetValueOrDefault(employeeField)) is not { } employee || !(await below()).Contains(employee)) continue;
            }
            var run = (JsonObject)then.DeepClone();
            if (!notify) run.Remove("when");
            if (await effect(run, rule, asOwner) is { Ok: false } refused) throw new InvalidOperationException(refused.FormError?.Texts.Select(t => t.Value).FirstOrDefault() ?? "An effect of a personal rule was refused.");
        }
        if (rules["set"] is not JsonObject set) return;
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (ModelFlows.Worked(set, record, ruleType, changes, name, [], person, asOwner.Values, null, rule) is { } problem) throw new InvalidOperationException(problem.Texts.Select(t => t.Value).FirstOrDefault());
        await RecordWrites.UpdateAsync(services, db, ruleType, one, rule, changes, name, ct);
    }
}
