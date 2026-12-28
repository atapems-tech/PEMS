using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The steps that ask and record a phase, and the phase columns of a grid.

/// <summary>
/// One change of a part of a record: before it <see cref="IRecordPhaseAccess"/> decides (its refusal is the answer), after it its log row is written, best
/// effort. The texts of the row have {value} placeholders (a format can follow a colon: {start:O}).
/// </summary>
public static partial class PhaseGuard
{
    [GeneratedRegex(@"\{(\w+)(?::(\w+))?\}")]
    private static partial Regex Placeholder();

    /// <summary>The model, the part and the action every use names (the part itself is looked up in the model when it runs).</summary>
    internal static IEnumerable<DefinitionFieldError> CheckNames(JsonObject o, string at)
    {
        if (!IsModelName(o["recordType"]))
            yield return new(at + "/recordType", "wrong-guard", "Def_Err_Type", "recordType is the address of the model with the phase access (module.model).");
        if (!RecordPhaseAccess.IsName(Str(o["part"])))
            yield return new(at + "/part", "wrong-guard", "Def_Err_Type", "part is a part of the phase access of the model.");
        if (!RecordPhaseAccess.Actions.Contains(Str(o["action"]) ?? "", StringComparer.Ordinal))
            yield return new(at + "/action", "wrong-guard", "Def_Err_Type", $"action must be one of: {string.Join(", ", RecordPhaseAccess.Actions)}.");
        if (o["logAs"] is not null && !RecordPhaseAccess.IsName(Str(o["logAs"])))
            yield return new(at + "/logAs", "wrong-guard", "Def_Err_Type", "logAs is the word the log keeps for the change: a letter, then letters or digits.");
    }

    /// <summary>The word the log keeps for a change: <c>logAs</c>, else the action.</summary>
    internal static string LogWord(JsonObject o) => Str(o["logAs"]) ?? Str(o["action"])!;

    /// <summary>Asks the phase access for the change <paramref name="p"/> names, on the record of the values recordId, recordRef and reason: the refusal, or
    /// null, with the decision itself.</summary>
    public static async Task<(ActionOutcome? Refusal, PhaseDecision? Decision)> DecideAsync(IServiceProvider services, JsonObject p,
        IReadOnlyDictionary<string, string?> values, PhaseCaller caller)
    {
        if (services.GetService<IRecordPhaseAccess>() is not { } phaseAccess)
            return (ActionOutcome.Refused(Msg(RecordPhaseAccess.NotSetUp.En, RecordPhaseAccess.NotSetUp.Fa)), null);
        var recordId = int.TryParse(values.GetValueOrDefault("recordId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : (int?)null;
        var decision = await phaseAccess.AuthorizeAsync(Str(p["recordType"])!, recordId, Str(p["part"])!, LogWord(p), caller,
            values.GetValueOrDefault("reason"), values.GetValueOrDefault("recordRef"));
        return (decision.Allowed ? null : ActionOutcome.Refused(decision.Text), decision);
    }

    /// <summary>A text with its {argument} placeholders filled from the arguments (a format can follow a colon); null for no text. Pure.</summary>
    public static string? Fill(string? template, IReadOnlyDictionary<string, object?> arguments)
        => template is null ? null : Placeholder().Replace(template, m =>
        {
            arguments.TryGetValue(m.Groups[1].Value, out var value);
            if (value is IFormattable f && m.Groups[2].Success) return f.ToString(m.Groups[2].Value, CultureInfo.InvariantCulture);
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        });
}

// The phase access as two steps of action.steps, for a write that is steps over models or entities:
//   { "handler": "phase.check", "parameters": { "recordType": "shop.order", "part": "Lines", "action": "Add", "optional": true }, "values": { "recordId":
//   "step:row.order", "recordRef": "field:id" } } ... the steps that write ...
//   { "handler": "phase.record", "parameters": { "recordType": "shop.order", "part": "Lines", "action": "Add", "optional": true, "audit": "Code={code};
//   Name={name}", "before": "Active=true" },
//     "values": { "recordId": "step:row.order", "recordRef": "step:saved.id" } }
// The step values name the record the decision is for (recordId), the row the log line is about (recordRef) and a reason (reason). "optional": a row that
// belongs to no record is not guarded: the step passes and writes nothing; without it a missing record refuses. check: a refusal is logged and is the answer of
// the step, in both languages; when it passes it returns "phase" (its key) and "stage" (the stage of the running workflow, empty without one) for the rules of
// the next steps. record: one log row, best effort (a failure never undoes the change); audit and before are texts with {value} placeholders of the step's
// values. "logAs" on both is the word the log keeps in place of the action, and the value "status" of record is the status the row names when the change itself
// moved the record (else the status it has now).
// The row of a refusal is kept: with "transaction": false it is written at once; inside a transaction, where it is rolled back with everything else, the
// refusal is logged again after the rollback, in a scope of its own (ActionAfterRollback). The row of a change is written with the change.
public abstract class PhaseGuardStep(IServiceScopeFactory scopes, string key) : DefinitionHandler(key), IActionHandler
{
    protected IServiceScopeFactory Scopes => scopes;
    protected abstract CatalogInputs Properties { get; }

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters is null) { errors.Required("", $"{Key} needs parameters: recordType, part and action."); return; }
        errors.ExpectOnly(parameters, Properties, "", $"a parameter of {Key}");
        errors.AddRange(PhaseGuard.CheckNames(parameters, ""));
        errors.Expect(parameters["optional"], IsYesNo, "/optional", "optional is true or false: a row that belongs to no record is not guarded.");
        foreach (var name in new[] { "audit", "before" })
            if (parameters[name] is { } text && Str(text) is not { Length: > 0 and <= 500 })
                errors.WrongType("/" + name, $"{name} is a text with {{value}} placeholders of the step's values.");
    }

    /// <summary>Whether the step has nothing to do: it is optional and the step was given no record.</summary>
    public static bool Skips(JsonObject? parameters, IReadOnlyDictionary<string, string?> values)
        => On(parameters?["optional"]) && string.IsNullOrWhiteSpace(values.GetValueOrDefault("recordId"));

    protected static ActionOutcome Passed() => ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal));

    protected static async Task<PhaseCaller> CallerAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var identity = string.IsNullOrEmpty(invocation.UserName) ? null
            : await db.Users.AsNoTracking().Where(u => u.UserName == invocation.UserName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct);
        return new PhaseCaller(identity?.Id, invocation.UserName, identity?.EmployeeId, invocation.Roles.ToList(), invocation.IpAddress);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (Skips(invocation.Parameters, invocation.Values)) return Passed();
        using var scope = ActionScope.Open(scopes);
        return await RunAsync(scope.ServiceProvider, invocation, ct);
    }

    protected abstract Task<ActionOutcome> RunAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct);
}

public sealed class PhaseCheckStep(IServiceScopeFactory scopes) : PhaseGuardStep(scopes, HandlerKey), IStepResultKeys
{
    public const string HandlerKey = "phase.check";
    protected override CatalogInputs Properties => PhaseInputs.Check;
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["phase", "stage"];

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters!;
        var caller = await CallerAsync(services, invocation, ct);
        var (refusal, decision) = await PhaseGuard.DecideAsync(services, p, invocation.Values, caller);
        if (refusal is not null && services.GetRequiredService<PEMSDbContext>() is { Database.CurrentTransaction: not null } db)
            ActionAfterRollback.Hold(db, async () =>
            {
                using var own = Scopes.CreateScope();
                await PhaseGuard.DecideAsync(own.ServiceProvider, p, invocation.Values, caller);
            });
        return refusal ?? ActionOutcome.Done(null, null,
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["phase"] = decision?.Phase, ["stage"] = decision?.Stage });
    }
}

public sealed class PhaseRecordStep(IServiceScopeFactory scopes) : PhaseGuardStep(scopes, HandlerKey)
{
    public const string HandlerKey = "phase.record";
    protected override CatalogInputs Properties => PhaseInputs.Record;

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters!;
        // nothing to write the row on
        if (!int.TryParse(invocation.Values.GetValueOrDefault("recordId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var recordId))
            return Passed();
        if (services.GetService<IRecordPhaseAccess>() is not { } phaseAccess) return Passed();
        var caller = await CallerAsync(services, invocation, ct);
        var values = invocation.Values.AsRoot();
        string? Given(string name) => invocation.Values.GetValueOrDefault(name);
        string? Row(string name) => PhaseGuard.Fill(Str(p[name]), values);
        await SideWork.TryAsync(services.GetService<ILoggerFactory>(), "The log of a saved change",
            () => phaseAccess.RecordChangeAsync(Str(p["recordType"])!, recordId,
            Str(p["part"])!, PhaseGuard.LogWord(p), caller, Given("recordRef"), Given("reason"), Row("before"), Row("audit"), Given("status")));
        return Passed();
    }
}

/// <summary>
/// The phase access of the record a grid row belongs to, as columns of an entity grid or of a grid over a model: <c>"phase": { "recordType": "shop.order",
/// "record": "OrderId", "columns": { "canRemove": "controls:Lines" } }</c>. <c>record</c> is the field of the row that holds the id of the record (or the key
/// of the entity itself). A column is <c>controls:Part</c> (whether the reader may change the part), <c>access:Part</c> (hidden, read, edit, correct),
/// <c>flag:name</c>, <c>phase</c>, <c>phaseTitle</c>, <c>final</c> or <c>canCorrect</c>. A computed column may read them. It is for a grid on one record or a
/// few: each record of a page is asked once.
/// </summary>
public static class PhaseColumns
{
    public const string Property = "phase";

    /// <summary>The names of the columns of a <c>phase</c> setting.</summary>
    public static IReadOnlyList<string> Names(JsonNode? node) => ((node as JsonObject)?["columns"] as JsonObject ?? []).Select(c => c.Key).ToList();

    private static bool IsColumn(string? spec)
        => spec is "phase" or "phaseTitle" or "final" or "canCorrect"
           || spec?.Split(':', 2) is ["controls" or "access" or "flag", var name] && RecordPhaseAccess.IsName(name);

    /// <summary>The check for a grid over a model: the key of a row is <c>id</c> and a field keeps its slug.</summary>
    public static void Validate(JsonNode? node, IReadOnlyList<string> fields, List<DefinitionFieldError> errors)
    {
        const string at = "/" + Property;
        if (node is null) return;
        if (node is not JsonObject o) { errors.WrongType(at, "phase is { recordType, record, columns }."); return; }
        KindChecks.UnknownProperties(o, at, PhaseInputs.Columns, errors);
        if (!IsModelName(o["recordType"]))
            errors.Required(at + "/recordType", "recordType is the address of the model with the phase access (module.model).");
        if (Str(o["record"]) is not { } record || record != "id" && !fields.Contains(record, StringComparer.Ordinal))
            errors.NotExposed(at + "/record", "record is the field of this data source that holds the id of the record.");
        if (o["columns"] is not JsonObject { Count: > 0 } columns)
            { errors.Required(at + "/columns", "columns names the columns: { name: controls:Part }."); return; }
        foreach (var (name, spec) in columns)
        {
            if (!RecordPhaseAccess.IsName(name))
                errors.InvalidName($"{at}/columns/{name}", "A column has a name: letters, digits, - and _, starting with a letter.");
            else if (fields.Append("id").Any(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)))
                errors.Add(new($"{at}/columns/{name}", "duplicate", "Def_Err_Type", $"'{name}' is the key of a field; a phase column has a name of its own."));
            if (!IsColumn(Str(spec)))
                errors.WrongType($"{at}/columns/{name}", "A phase column is controls:Part, access:Part, flag:name, phase, phaseTitle, final or canCorrect.");
        }
    }

    /// <summary>The value of one column; a page that is not there (no such record) shows no control.</summary>
    internal static object? Value(string? spec, PhasePage? page, bool persian)
    {
        var parts = (spec ?? "").Split(':', 2);
        return parts[0] switch
        {
            "controls" => page?.Shows(parts[^1]) ?? false,
            "access" => RecordPhaseAccess.Word(page?.LevelOf(parts[^1]) ?? PhaseLevel.Hidden),
            "flag" => page?.Flag(parts[^1]) ?? false,
            "phase" => page?.Phase.Key,
            "phaseTitle" => page?.Phase.Title.In(persian),
            "final" => page?.Phase.Final ?? false,
            "canCorrect" => page?.CanCorrect ?? false,
            _ => null,
        };
    }

    /// <summary>Fills the phase columns of the rows; the column <paramref name="key"/> of the rows that holds the id of the record.</summary>
    public static async Task FillAsync(IServiceProvider services, JsonNode? node, string key, IReadOnlyList<Dictionary<string, object?>> rows,
        IReadOnlyCollection<string> roles, string culture)
    {
        if (node is not JsonObject o || o["columns"] is not JsonObject columns || rows.Count == 0) return;
        var recordType = Str(o["recordType"]) ?? "";
        var phaseAccess = services.GetService<IRecordPhaseAccess>();
        var pages = new Dictionary<int, PhasePage?>();
        foreach (var row in rows)
        {
            PhasePage? page = null;
            if (phaseAccess is not null && RecordLookups.Id(EntityJson.Show(row.GetValueOrDefault(key))) is { } id && !pages.TryGetValue(id, out page))
                pages[id] = page = await phaseAccess.PageAsync(recordType, id, roles);
            foreach (var (name, spec) in columns) row[name] = Value(Str(spec), page, culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase));
        }
    }
}
