using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// Rules that people keep for themselves, applied to a record that reaches them (a flow effect; it names no module or model). The rules are a help, never a
// gate: a failure is logged, what they wrote is undone (a savepoint), and the step goes on.

public static class RecordPersonalRules
{
    public const string Kind = "personal-rules";
    public const int MaxThen = 6, MaxLookups = 4, MaxRules = 200;
    public static readonly string[] Roots = ["row", "record", "user", "lookups"];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("flow.effect.rules");
    private static readonly string[] ThenKinds = ["create-record", "update-records", "notify"];

    public static void Check(JsonObject effect, string at, List<DefinitionFieldError> errors, Action<JsonNode, string> effects)
    {
        if (!IsModelName(effect["model"]))
            errors.Required(at + "/model", "A personal-rules effect names the model of the rules as module.model (slugs).");
        if (effect["where"] is { } where && where is not JsonObject) errors.WrongType(at + "/where", "where is an object: a field of the rules to a value.");
        if (effect["rules"] is not JsonObject rules) { errors.Required(at + "/rules", "rules is { owner, to, order, when, lookups, set, then }."); return; }
        errors.ExpectOnly(rules, Properties, at + "/rules");
        if (!Slug.IsValid(Str(rules["owner"]))) errors.Required(at + "/rules/owner", "owner is the field of a rule that holds the user id of its owner.");
        if (rules["order"] is { } order && !Slug.IsValid(Str(order))) errors.InvalidName(at + "/rules/order", "order is a field of a rule.");
        if (rules["to"] is null) errors.Required(at + "/rules/to", "to names whose rules run (the targets of a notify effect).");
        else RecordNotify.Check(new JsonObject { ["to"] = rules["to"]!.DeepClone() }, at + "/rules", errors);
        if (rules["when"] is { } when) CheckWhen(when, at + "/rules/when", errors);
        if (rules["lookups"] is { } lookups
            && !(lookups is JsonObject { Count: >= 1 and <= MaxLookups } named && named.All(l => RecordLookups.IsName(l.Key) && Slug.IsValid(Str(l.Value)))))
            errors.WrongType(at + "/rules/lookups", $"lookups is an object of 1 to {MaxLookups} names, each a lookup field of a rule.");
        if (rules["set"] is { } set && set is not JsonObject { Count: > 0 })
            errors.WrongType(at + "/rules/set", "set is an object: a field of the rule to an expression.");
        if (rules["then"] is not JsonArray { Count: >= 1 and <= MaxThen } then)
            { errors.Required(at + "/rules/then", $"then is a list of 1 to {MaxThen} effects."); return; }
        for (var i = 0; i < then.Count; i++)
        {
            var e = $"{at}/rules/then/{i}";
            if (then[i] is not JsonObject one || !ThenKinds.Contains(Str(one["kind"])))
                { errors.Add(new(e + "/kind", "unknown-kind", "Def_Err_Type", "kind is one of " + string.Join(", ", ThenKinds) + ".")); continue; }
            if (one["subordinate"] is { } below && !Slug.IsValid(Str(below)))
                errors.InvalidName(e + "/subordinate", "subordinate is the field of the rule that holds an employee.");
            if (one["when"] is { } only && Str(one["kind"]) != "notify") CheckWhen(only, e + "/when", errors);
        }
        effects(new JsonArray(then.OfType<JsonObject>()
            .Select(t => { var copy = (JsonObject)t.DeepClone(); copy.Remove("subordinate"); if (Str(copy["kind"]) != "notify") copy.Remove("when");
            return (JsonNode)copy; }).ToArray()), at + "/rules/then");
    }

    private static void CheckWhen(JsonNode when, string at, List<DefinitionFieldError> errors)
    {
        errors.ExpectExpression(when, Roots, at, "when is an expression over row, record, user and lookups.", 4000);
    }

    /// <summary>Whether an expression over the rule, the record, the owner and the rule's looked-up rows holds (no expression: yes; One that cannot be worked
    /// out throws).</summary>
    public static bool Holds(string? when, IReadOnlyDictionary<string, object?> rule, IReadOnlyDictionary<string, object?> record, FlowUser owner,
        IReadOnlyDictionary<string, object?> lookups, DateTime now)
    {
        if (when is null) return true;
        return ExpressionCompiler.Compile(when, Roots).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal)
        { ["row"] = RecordPosting.Shown(rule), ["record"] = RecordPosting.Shown(record), ["user"] = owner.Root(), ["lookups"] = lookups }, now));
    }

    internal static Task RunAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id, IReadOnlyDictionary<string, object?> record,
        JsonObject spec, ActionInvocation invocation,
        Func<JsonObject, IReadOnlyDictionary<string, object?>, ActionInvocation, Task<ActionOutcome?>> effect, CancellationToken ct)
        => AloneAsync(services, db, $"the personal rules of {Str(spec["model"])} on {type.Key}", id,
            () => ApplyAsync(services, db, type, id, record, spec, invocation, effect, ct), ct);

    /// <summary>Runs <paramref name="work"/> so that its failure is logged and undone alone: the step, and the other rules, go on without it.</summary>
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
            else services.GetService<ILoggerFactory>()?.CreateLogger("PEMS.Web.Definitions.RecordPersonalRules")
                .LogError(e, "{What} {Id} failed; the step goes on without it.", what, id);
            if (transaction is not null) await transaction.RollbackToSavepointAsync(savepoint, ct);
        }
    }

    private static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id, IReadOnlyDictionary<string, object?> record,
        JsonObject spec, ActionInvocation invocation,
        Func<JsonObject, IReadOnlyDictionary<string, object?>, ActionInvocation, Task<ActionOutcome?>> effect, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordModelRegistry>();
        if (spec["rules"] is not JsonObject rules || await registry.GetAsync(Str(spec["model"]), ct) is not { } ruleType
            || ruleType.Field(Str(rules["owner"])) is not { } owner) return;
        var people = await RecordNotify.FindAsync(services, db, type, id, record, (rules["to"] as JsonArray ?? []).OfType<JsonObject>(), ct);
        foreach (var (personId, name) in people.DistinctBy(p => p.Id))
        {
            if (name is null) continue;
            var parameters = new List<object?>();
            var mine = new RecordFilter(ruleType, parameters);
            mine.Fixed(spec["where"] as JsonObject, name);
            mine.Add($"{RecordSql.Column(ruleType, owner.Name)} = {mine.Param(personId)}");
            var ruleId = RecordSql.Column(ruleType, "id");
            var order = Str(rules["order"]) is { } by && ruleType.Field(by) is not null ? RecordSql.Column(ruleType, by) + ", " + ruleId : ruleId;
            var ids = (await RecordDb.RowsAsync(db, $"SELECT TOP ({MaxRules}) {ruleId} FROM {RecordSql.Quoted(ruleType.Key)}{mine.Sql} ORDER BY {order};",
                parameters, ["id"], ct)).Select(r => RecordLookups.Id(r["id"])).OfType<int>().ToList();
            if (ids.Count == 0) continue;

            var roles = await FlowUser.RolesAsync(db, personId, ct);
            var seenBy = new List<object?>();
            if (await SeenSqlAsync(services, type, id, name, roles, seenBy, ct) is not { } seen
                || await RecordDb.CountAsync(db, seen, seenBy, ct) == 0) continue;

            var person = await FlowUser.WithNameAsync(db, await FlowUser.OfAsync(db, name, roles, ct), ct);
            IReadOnlySet<int>? staff = null;
            var asOwner = invocation with { UserName = name, Roles = roles };
            async Task<IReadOnlySet<int>> BelowAsync() => staff ??= person.Employee is { } boss
                && services.GetService<PEMS.Application.Organization.IOrganizationSubordinateResolver>() is { } chart
                ? (await chart.GetSubordinatesAsync(boss, ct: ct)).Select(s => s.EmployeeId).ToHashSet() : [];
            foreach (var one in ids)
                await AloneAsync(services, db, $"the personal rule {one} of {ruleType.Key} on {type.Key}", id,
                    () => OneAsync(services, db, registry, type, ruleType, one, record, rules, person, name, BelowAsync, effect, asOwner, ct), ct);
        }
    }

    /// <summary>The count of the record for the owner of the rules, under exactly the rights the owner has: what the owner may not see is not touched by the
    /// owner's rules. Null when the owner may not read the model at all.</summary>
    public static async Task<string?> SeenSqlAsync(IServiceProvider services, RecordModel type, int id, string name, IReadOnlyCollection<string> roles,
        List<object?> parameters, CancellationToken ct)
    {
        if (!await RecordAccess.CanReadAsync(services, type, roles, ct)) return null;
        type = await RecordRowAccess.BindAsync(services, type, roles, ct);
        var seen = new RecordFilter(type, parameters);
        RecordRowAccess.Apply(seen, type, roles, name);
        seen.Add($"{RecordSql.Column(type, "id")} = {seen.Param(id)}");
        return $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)}{seen.Sql};";
    }

    private static async Task OneAsync(IServiceProvider services, PEMSDbContext db, RecordModelRegistry registry, RecordModel type, RecordModel ruleType,
        int one,
        IReadOnlyDictionary<string, object?> record, JsonObject rules,
        FlowUser person, string name, Func<Task<IReadOnlySet<int>>> below,
            Func<JsonObject, IReadOnlyDictionary<string, object?>, ActionInvocation, Task<ActionOutcome?>> effect, ActionInvocation asOwner,
            CancellationToken ct)
    {
        if (await RecordFields.RowAsync(db, ruleType, one, ct) is not { } rule) return;
        var lookups = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (alias, field) in rules["lookups"] as JsonObject ?? [])
            lookups[alias] = ruleType.Field(Str(field))?.Target is { } target && await registry.GetAsync(target, ct) is { } targetType
                && RecordLookups.Id(rule.GetValueOrDefault(Str(field)!)) is { } targetId
                ? (await RecordFields.RowAsync(db, targetType, targetId, ct))?.ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value),
                    StringComparer.Ordinal) : null;
        if (!Holds(Str(rules["when"]), rule, record, person, lookups, Clock.Now)) return;
        foreach (var then in (rules["then"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var notify = Str(then["kind"]) == "notify";
            if (!notify && !Holds(Str(then["when"]), rule, record, person, lookups, Clock.Now)) continue;
            if (Str(then["subordinate"]) is { } employeeField)
            {
                if (RecordLookups.Id(rule.GetValueOrDefault(employeeField)) is not { } employee || !(await below()).Contains(employee)) continue;
            }
            var run = (JsonObject)then.DeepClone();
            if (!notify) run.Remove("when");
            if (await effect(run, rule, asOwner) is { Ok: false } refused)
                throw new InvalidOperationException(refused.FormError?.Texts.Select(t => t.Value).FirstOrDefault()
                    ?? "An effect of a personal rule was refused.");
        }
        if (rules["set"] is not JsonObject set) return;
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (ModelFlows.Worked(set, record, ruleType, changes, name, person.Roles, person, asOwner.Values, null, rule) is { } problem)
            throw new InvalidOperationException(problem.Texts.Select(t => t.Value).FirstOrDefault());
        await RecordWrites.UpdateAsync(services, db, ruleType, one, rule, changes, name, ct);
    }
}
