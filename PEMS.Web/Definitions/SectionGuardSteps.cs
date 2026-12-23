using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): the section guard (OperationSectionGuard, the "sectionGuard" of operation.invoke) as two steps of action.steps, so a write that is steps over models asks the
// same guard and leaves the same change line as the operation it replaces:
//   { "handler": "section-guard.check",  "parameters": { "section": "Crew", "action": "Add", "optional": true }, "values": { "workOrderId": "step:row.work-order", "recordRef": "field:id" } }
//   ... the steps that write ...
//   { "handler": "section-guard.record", "parameters": { "section": "Crew", "action": "Add", "optional": true, "audit": "Code={code}; Name={name}", "before": "Active=true" },
//     "values": { "workOrderId": "step:row.work-order", "recordRef": "step:saved.id" } }
// The step values name the owner the guard decides for (workOrderId), the record the line is about (recordRef) and a reason (reason). "optional": a record that has no owner is not
// guarded: the step passes and writes nothing; without it a missing owner refuses. check: the guard decides (a refusal is logged by the guard and is the answer of the step, in both
// languages). record: one change line, best effort (a failure never undoes the change); audit and before are texts with {value} placeholders of the step's values.
// In an action with "transaction": false the refusal line of the guard is kept and the change line is written after the save, as operation.invoke does; inside a transaction a refusal
// rolls the guard's own line back with everything else.
public abstract class SectionGuardStep(IServiceScopeFactory scopes) : IActionHandler
{
    public abstract string Key { get; }
    public IReadOnlyCollection<string>? AllowedRoles => null;
    protected abstract IReadOnlySet<string> Properties { get; }

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (parameters is null) return [new("", "required", "Def_Err_Required", $"{Key} needs parameters: section and action.")];
        foreach (var p in parameters) if (!Properties.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of {Key}."));
        if (!Enum.TryParse<WoSection>(EntityJson.Str(parameters["section"]), out _)) errors.Add(new("/section", "wrong-guard", "Def_Err_Type", $"section must be one of: {string.Join(", ", Enum.GetNames<WoSection>())}."));
        if (!Enum.TryParse<WoSectionAction>(EntityJson.Str(parameters["action"]), out _)) errors.Add(new("/action", "wrong-guard", "Def_Err_Type", $"action must be one of: {string.Join(", ", Enum.GetNames<WoSectionAction>())}."));
        if (parameters["optional"] is { } optional && !(optional is JsonValue ov && ov.TryGetValue<bool>(out _))) errors.Add(new("/optional", "wrong-type", "Def_Err_Type", "optional is true or false: a record without an owner is not guarded."));
        foreach (var name in new[] { "audit", "before" })
            if (parameters[name] is { } text && EntityJson.Str(text) is not { Length: > 0 and <= 500 }) errors.Add(new("/" + name, "wrong-type", "Def_Err_Type", $"{name} is a text with {{value}} placeholders of the step's values."));
        return errors;
    }

    /// <summary>Whether the step has nothing to do: it is optional and the step was given no owner.</summary>
    public static bool Skips(JsonObject? parameters, IReadOnlyDictionary<string, string?> values)
        => parameters?["optional"] is JsonValue v && v.TryGetValue<bool>(out var optional) && optional && string.IsNullOrWhiteSpace(values.GetValueOrDefault("workOrderId"));

    protected static async Task<WoCaller> CallerAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        var identity = string.IsNullOrEmpty(invocation.UserName) ? null
            : await db.Users.AsNoTracking().Where(u => u.UserName == invocation.UserName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct);
        return new WoCaller(identity?.Id, invocation.UserName, identity?.EmployeeId, invocation.Roles.ToList(), invocation.IpAddress);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (Skips(invocation.Parameters, invocation.Values)) return ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal));
        using var scope = ActionScope.Open(scopes);
        return await RunAsync(scope.ServiceProvider, invocation, ct);
    }

    protected abstract Task<ActionOutcome> RunAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct);
}

public sealed class SectionGuardCheckStep(IServiceScopeFactory scopes) : SectionGuardStep(scopes)
{
    public const string HandlerKey = "section-guard.check";
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal) { "section", "action", "optional" };
    public override string Key => HandlerKey;
    protected override IReadOnlySet<string> Properties => Names;

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters!;
        var guard = new JsonObject { ["section"] = EntityJson.Str(p["section"]), ["action"] = EntityJson.Str(p["action"]), ["workOrderId"] = "field:workOrderId", ["recordRef"] = "field:recordRef", ["reason"] = "field:reason" };
        var (refusal, _) = await OperationSectionGuard.AuthorizeAsync(services, guard, source => source is null ? null : invocation.Values.GetValueOrDefault(source[6..]), invocation.Culture, await CallerAsync(services, invocation, ct));
        return refusal ?? ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal));
    }
}

public sealed class SectionGuardRecordStep(IServiceScopeFactory scopes) : SectionGuardStep(scopes)
{
    public const string HandlerKey = "section-guard.record";
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal) { "section", "action", "optional", "audit", "before" };
    public override string Key => HandlerKey;
    protected override IReadOnlySet<string> Properties => Names;

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters!;
        var done = ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal));
        if (!int.TryParse(invocation.Values.GetValueOrDefault("workOrderId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var owner)) return done;   // nothing to write the line on
        var values = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal);
        var plan = new SectionGuardPlan(owner, Enum.Parse<WoSection>(EntityJson.Str(p["section"])!), Enum.Parse<WoSectionAction>(EntityJson.Str(p["action"])!),
            invocation.Values.GetValueOrDefault("reason"), invocation.Values.GetValueOrDefault("recordRef"), EntityJson.Str(p["audit"]));
        await OperationSectionGuard.RecordAsync(services, plan, await CallerAsync(services, invocation, ct), values, null, OperationSectionGuard.Fill(EntityJson.Str(p["before"]), values));
        return done;
    }
}
