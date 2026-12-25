using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1399: the steps of an action that start and stop a flow beside a record (FlowPlace); workflow.transition moves it, with the same recordType and flow.
//   { "handler": "workflow.start",  "parameters": { "recordType": "shop.order", "flow": "shop.order-approval", "permission": "Order.Approve" },
//     "values": { "recordId": "step:order.id", "participants": "field:roles" } }
//   { "handler": "workflow.cancel", "parameters": { "recordType": "shop.order", "flow": "shop.order-approval", "transition": "cancel" }, "values": { "recordId": "field:id", "reason": "field:note" } }
// start: the user needs the create (else the edit) right of the record type, and sees the row (permission: every row for its holder). participants are the role names (with commas) that vote in the first
// status when it leaves them to the step ("participants": { "given": true }). A flow that is still running is refused; one that has ended starts again. It returns instanceId, the id of the record.
// cancel: the user needs the edit right and sees the row. It takes the named transition, which is "by": "step", without asking who may take it, with the reason as its comment. A flow that does not run is
// left as it is. It returns cancelled (true or false).

/// <summary>What workflow.start and workflow.cancel share: their parameters, and the record they work on.</summary>
public abstract class FlowStep(IServiceScopeFactory scopes) : IActionHandler, IStepResultKeys, IAccessGate<ActionInvocation>
{
    /// <summary>The parameter that names the flow beside the record.</summary>
    public const string Flow = "flow";

    public abstract string Key { get; }
    public IReadOnlyCollection<string>? AllowedRoles => null;
    protected abstract string Result { get; }
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => [Result];

    /// <summary>The right of the record type the step asks for.</summary>
    protected abstract string? RightOf(RecordType type);
    protected abstract Task<ActionOutcome> RunAsync(IServiceProvider services, RecordType type, int id, ActionInvocation invocation, CancellationToken ct);

    protected static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    protected ActionOutcome Done(string value) => ActionOutcome.Done(null, null, new Dictionary<string, string?>(StringComparer.Ordinal) { [Result] = value });

    public virtual IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        foreach (var name in CatalogInputs.Of("action:" + Key).Unknown(parameters ?? [])) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a parameter of {Key}."));
        CheckFlow(parameters, errors);
        if (parameters?[Flow] is null) errors.Add(new("/" + Flow, "required", "Def_Err_Required", "flow is the address (module.flow) of the flow beside the record."));
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);
        return errors;
    }

    /// <summary>The check of the parameter <see cref="Flow"/>, when it is there.</summary>
    public static void CheckFlow(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Flow] is { } flow && !RecordSql.IsModelKey(EntityJson.Str(flow), out _, out _)) errors.Add(new("/" + Flow, "wrong-type", "Def_Err_Type", "flow is the address (module.flow) of a flow beside the record."));
    }

    /// <summary>The rights part of the run, no row read; the run and <see cref="MayAsync"/> ask this one check.</summary>
    private async Task<(RecordType? Type, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (await FlowPlace.NamedAsync(services, EntityJson.Str(p?["recordType"]), EntityJson.Str(p?[Flow]), ct) is not { } type) return (null, GateResult.Stop(ActionOutcome.Refused(ModelFlows.NotSetUpText)));
        var denied = GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید.")));
        if (!await RecordAccess.CanWriteAsync(services, type, RightOf(type), invocation.Roles, ct)) return (null, denied);
        return await RecordAccess.RowsForAsync(services, type, EntityJson.Str(p?[RecordAccess.Permission]), invocation.Roles, ct) is { } rows ? (rows, GateResult.Pass) : (null, denied);
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return !(await GateAsync(scope.ServiceProvider, invocation, ct)).Gate.Denied;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (!int.TryParse(invocation.Values.GetValueOrDefault("recordId") ?? invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return ActionOutcome.Refused(Msg("The record is missing.", "رکورد مشخص نیست."));
        using var scope = ActionScope.Open(scopes);
        var (type, gate) = await GateAsync(scope.ServiceProvider, invocation, ct);
        if (gate.Refusal is { } refused) return refused;
        return await RecordRowAccess.CanSeeAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), type!, id, invocation.Roles, invocation.UserName, ct)
            ? await RunAsync(scope.ServiceProvider, type!, id, invocation, ct) : type!.NotFound();
    }
}

/// <summary><c>workflow.start</c> (see the file comment).</summary>
public sealed class WorkflowStartAction(IServiceScopeFactory scopes) : FlowStep(scopes)
{
    /// <summary>The value with the role names of the participants of the status the record enters.</summary>
    public const string Participants = "participants";

    public override string Key => "workflow.start";
    protected override string Result => "instanceId";
    protected override string? RightOf(RecordType type) => type.CreatePermission ?? type.EditPermission;

    /// <summary>The role names of a <see cref="Participants"/> value, each once (case ignored), or null when it names none. Pure.</summary>
    public static IReadOnlyList<string>? ParticipantsOf(string? value)
        => (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } roles ? roles : null;

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, RecordType type, int id, ActionInvocation invocation, CancellationToken ct)
        => await ModelFlows.StartBesideAsync(services, type, id, invocation, ct) is { } refused ? refused : Done(id.ToString(CultureInfo.InvariantCulture));
}

/// <summary><c>workflow.cancel</c> (see the file comment).</summary>
public sealed class WorkflowCancelAction(IServiceScopeFactory scopes) : FlowStep(scopes)
{
    /// <summary>The parameter that names the transition the step takes.</summary>
    public const string Transition = "transition";

    public override string Key => "workflow.cancel";
    protected override string Result => "cancelled";
    protected override string? RightOf(RecordType type) => type.EditPermission;

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => Slug.IsValid(EntityJson.Str(parameters?[Transition])) ? base.ValidateParameters(parameters)
            : [.. base.ValidateParameters(parameters), new("/" + Transition, "required", "Def_Err_Required", "transition is the slug of the step that ends the flow (\"by\": \"step\").")];

    protected override async Task<ActionOutcome> RunAsync(IServiceProvider services, RecordType type, int id, ActionInvocation invocation, CancellationToken ct)
    {
        if (await ModelFlows.IdleAsync(services, type, id, ct)) return Done("false");
        var reason = invocation.Values.GetValueOrDefault("reason")?.Trim();
        var taken = await ModelFlows.TakeUnaskedAsync(services, type, id, EntityJson.Str(invocation.Parameters![Transition])!, reason is { Length: > 0 } ? reason : null, invocation, ct);
        return taken.Ok ? Done("true") : taken;
    }
}
