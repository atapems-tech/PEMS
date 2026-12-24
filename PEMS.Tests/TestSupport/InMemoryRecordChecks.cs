using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1350: the parts of the record steps that read other rows, over the in-memory rows: a where with operators, <c>param:</c>, <c>exists</c> and <c>inTree</c>; the rule set a write names (the conditions
/// and the order are the engine's own, <see cref="RecordRules.Asked"/> and <see cref="RecordRules.Broken"/>; only the counts are read here); the unique groups; the rows of a record source for
/// record.create-rows; and workflow.start and workflow.execute on the runtime a test gives.
/// </summary>
public sealed partial class InMemoryRecordSteps
{
    private static string? Word(object? value) => RecordPosting.Text(value) is { Length: > 0 } text ? text : null;

    private static object? Plain(JsonNode? node, Func<string, string?> param)
        => node is not JsonValue v ? null : v.TryGetValue<bool>(out var on) ? on : v.TryGetValue<string>(out var text)
            ? text.StartsWith("param:", StringComparison.Ordinal) ? param(text[6..].TrimEnd('?')) : text
            : v.TryGetValue<decimal>(out var number) ? number : throw new NotSupportedException($"{node.ToJsonString()} has no stand-in.");

    /// <summary>Whether a row fits a where. A required <c>param:</c> without a value fits no row, as in the engine.</summary>
    private static bool Fits(PEMSDbContext db, IReadOnlyDictionary<string, object?> row, JsonObject? where, Func<string, string?> param)
    {
        foreach (var (name, asked) in where ?? [])
        {
            if (name is "exists" or "notExists")
            {
                var spec = (JsonObject)asked!;
                var other = new Model(db, (string)spec["model"]!);
                var any = other.Rows(db).Select(other.Row).Any(r => (spec["match"] as JsonObject ?? []).All(m => Same(r[m.Key], row[(string)m.Value!])) && Fits(db, r, spec["where"] as JsonObject, param));
                if (any != (name == "exists")) return false;
                continue;
            }
            var held = row[name];
            foreach (var (op, given) in asked is JsonObject o ? o.ToList() : [new KeyValuePair<string, JsonNode?>("eq", asked)])
            {
                if (given is JsonValue p && p.TryGetValue<string>(out var text) && text.StartsWith("param:", StringComparison.Ordinal) && Word(param(text[6..].TrimEnd('?'))) is null)
                {
                    if (text.EndsWith('?')) continue;
                    return false;
                }
                var fits = op switch
                {
                    "eq" => Same(held, Plain(given, param)),
                    "ne" => !Same(held, Plain(given, param)),
                    "in" => ((JsonArray)given!).Any(x => Same(held, Plain(x, param))),
                    "notIn" => !((JsonArray)given!).Any(x => Same(held, Plain(x, param))),
                    "inTree" => InTree(db, held, (JsonObject)given!, param),
                    _ => throw new NotSupportedException($"The operator {op} has no stand-in."),
                };
                if (!fits) return false;
            }
        }
        return true;
    }

    private static List<object> Entities(PEMSDbContext db, string entity, out Type type, out string id)
    {
        var mapped = db.Model.GetEntityTypes().Single(t => t.ClrType.Name == entity);
        (type, id) = (mapped.ClrType, mapped.FindPrimaryKey()!.Properties.Single().Name);
        return ((System.Collections.IEnumerable)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(type).Invoke(db, null)!).Cast<object>().ToList();
    }

    /// <summary>inTree over a mapped entity: the held id is the asked one, one of its ancestors (side up) or one of its descendants (side down).</summary>
    private static bool InTree(PEMSDbContext db, object? held, JsonObject spec, Func<string, string?> param)
    {
        if (Word(held) is not { } id) return (bool?)spec["orEmpty"] == true;
        if (Word(Plain(spec["of"], param)) is not { } of) return false;
        var parents = Entities(db, (string)spec["entity"]!, out var type, out var key).ToDictionary(e => Word(type.GetProperty(key)!.GetValue(e))!, e => Word(type.GetProperty((string)spec["parent"]!)!.GetValue(e)));
        var (from, to) = (string?)spec["side"] == "up" ? (of, id) : (id, of);
        for (string? at = from; at is not null; at = parents.GetValueOrDefault(at)) if (at == to) return true;
        return false;
    }

    /// <summary>The first rule the row breaks among the rules the write asks (the set it names), with the counts read from the in-memory rows. A rule over settings, lookups or holds has no stand-in here.</summary>
    private static RecordRule? Broken(PEMSDbContext db, Model model, string set, Dictionary<string, object?> row, Dictionary<string, object?>? stored)
    {
        var rules = RecordRules.Asked(model.Kind.Rules, set, deleting: false) ?? throw new InvalidOperationException($"{model.Kind.Key} has no rule of the set {set}.");
        string? Own(string name) => Word(row.GetValueOrDefault(name));
        var counts = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>();
        foreach (var rule in rules.Where(r => r.Counts.Count > 0))
            counts[rule] = rule.Counts.ToDictionary(c => c.Name, c => (object?)(double)CountOf(c));
        return RecordRules.Broken(rules, row, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), counts, DateTime.Now, null, stored);

        int CountOf(RecordRuleCount c)
        {
            var match = c.Match ?? [];
            if (c.Entity is { } entity)
                return match.Any(m => Own((string)m.Value!) is null) ? 0 : Entities(db, entity, out var type, out _).Count(e =>
                    match.All(m => Same(type.GetProperty(m.Key)!.GetValue(e), Own((string)m.Value!))) && (c.Where ?? []).All(w => Same(type.GetProperty(w.Key)!.GetValue(e), Plain(w.Value, Own))));
            var counted = new Model(db, c.RecordType);
            return counted.Rows(db).Select(counted.Row).Count(r => match.All(m => Same(r[m.Key], Own((string)m.Value!))) && Fits(db, r, c.Where, Own)
                && !(stored is not null && counted.Kind.Key == model.Kind.Key && Same(r["id"], stored["id"])));
        }
    }

    /// <summary>The refusal of a write: the rule it breaks (beside its field), or the unique group another row holds.</summary>
    private static ActionOutcome? Checked(PEMSDbContext db, Model model, JsonObject p, Dictionary<string, object?> row, Dictionary<string, object?>? stored)
    {
        if ((string?)p["rules"] is { } set && Broken(db, model, set, row, stored) is { } broken)
        {
            var message = RecordRules.MessageOf(broken);
            string Fill(string culture) => row.Aggregate(message.Resolve(CultureInfo.GetCultureInfo(culture)), (t, v) => t.Replace("{" + v.Key + "}", Word(v.Value) ?? ""));
            return ActionOutcome.Refused(TranslatableText.Of(("en", Fill("en")), ("fa", Fill("fa"))));
        }
        foreach (var unique in p["unique"] as JsonArray ?? [])
            if (unique!["where"] is JsonObject where && model.Rows(db).Select(model.Row).Any(r => (stored is null || !Same(r["id"], stored["id"]))
                && unique["fields"]!.AsArray().All(f => Same(r[(string)f!], row[(string)f!])) && Fits(db, r, where, _ => null)))
                return Refuse(unique["message"], new Dictionary<string, string?>());
        return null;
    }

    /// <summary>record.create-rows from a shipped record source: its fixed where with the args, the labels of its lookups, then the engine's own <see cref="RecordCreateRowsAction.Records"/>.</summary>
    private static async Task<ActionOutcome> CreateRowsAsync(PEMSDbContext db, JsonObject p, ActionInvocation invocation, CancellationToken ct)
    {
        var source = (JsonObject)ShippedDefinitions.Payload("data-source", (string)p["source"]!)["parameters"]!;
        var read = new Model(db, (string)source["recordType"]!);
        string? Arg(string name) => Word(Plain((p["args"] as JsonObject)?[name], v => invocation.Values.GetValueOrDefault(v)));
        var rows = read.Rows(db).Select(read.Row).Where(r => Fits(db, r, source["where"] as JsonObject, Arg)).ToList();
        foreach (var look in (source["lookups"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var target = read.Kind.Field((string)look["field"]!)!.Target!;
            var label = (string)look["label"]!;
            Dictionary<string, object?> labels;
            if (target.StartsWith("entity:", StringComparison.Ordinal))
                labels = Entities(db, target[7..], out var type, out var key).ToDictionary(e => Word(type.GetProperty(key)!.GetValue(e))!, e => type.GetProperty(label)!.GetValue(e));
            else
            {
                var other = new Model(db, target);
                labels = other.Rows(db).Select(other.Row).ToDictionary(r => Word(r["id"])!, r => r[label]);
            }
            foreach (var row in rows) row[(string)look["name"]!] = Word(row[(string)look["field"]!]) is { } id ? labels.GetValueOrDefault(id) : null;
        }
        var made = new Model(db, (string)p["recordType"]!);
        var (records, problem) = RecordCreateRowsAction.Records(made.Kind, p, rows, invocation.Values, invocation.UserName, DateTime.Now);
        if (records is null) return ActionOutcome.Refused(problem!);
        var employee = await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        foreach (var record in records)
        {
            var entity = made.New();
            foreach (var field in made.Kind.Fields.Where(f => f.Default is not null)) made.Set(entity, field.Name, RecordValues.Default(field, field.Default, invocation.UserName, employee));
            foreach (var (slug, value) in record) made.Set(entity, slug, value);
            db.Add(entity);
        }
        await db.SaveChangesAsync(ct);
        return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["count"] = records.Count.ToString(CultureInfo.InvariantCulture) });
    }

    /// <summary>workflow.start and workflow.execute on the runtime the test registered; the workflow is the head of the shipped flow. A refusal of the runtime is the refusal of the step.</summary>
    private static async Task<ActionOutcome> OnRuntimeAsync(IWorkflowRuntime runtime, PEMSDbContext db, JsonObject p, ActionInvocation invocation, bool start)
    {
        var employee = await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync();
        var record = int.Parse(invocation.Values["recordId"]!, CultureInfo.InvariantCulture);
        var type = (string)p["objectType"]!;
        try
        {
            if (start)
            {
                var head = p["workflow"] is { } named ? ShippedDefinitions.Payload("workflow", (string)named!) : p;
                await runtime.StartInstanceAsync((string)head["module"]!, type, record, (string)head["context"]!, null, employee);
            }
            else
            {
                var instance = await runtime.GetInstanceAsync(type, record) ?? throw new InvalidOperationException("The workflow is not running.");
                await runtime.ExecuteActionAsync(instance.WorkflowInstanceId, invocation.Values["actionType"]!, employee, invocation.Roles.ToList(), invocation.Values.GetValueOrDefault("comment"), null, null);
            }
            return ActionOutcome.Done();
        }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException) { return ActionOutcome.Refused(TranslatableText.Literal(e.Message)); }
    }
}
