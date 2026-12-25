using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;
using PEMS.UI.Abstractions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-999 (ADR-0017): the process of a module as a definition. The `workflow` kind is the shipped workflow document (SCRUM-517) kept in the definition tables; WorkflowDefinitionApplier ships it at
// start. `workflow.start` starts an instance for a record of a record type (usually a step after record.create); `workflow.execute` (existing) runs its actions; RecordStatusEventSink keeps the record's
// `status` field equal to the business status of the current stage (the stage key unless the document names another), "completed" or "rejected" at the end.

/// <summary>The <c>workflow</c> definition kind: <c>{ "module": "ToolLoans", "context": "LoanApproval", "name": "Tool loan approval", "stages": [ { "key": "requested", "name": "Requested", "nameFa": "...",
/// "order": 1, "responsibleRole": "ToolLoans.StoreKeeper" } ], "transitions": [ { "from": null, "to": "requested", "action": "Start" } ] }</c>.
/// SCRUM-1255: a workflow of the redesign (key <c>module.model</c>, statuses and transitions by slug) is checked by <see cref="SlugWorkflowShape"/>; the document above stays valid.</summary>
public sealed class WorkflowDefinitionKind : IDefinitionKind
{
    private static readonly Regex StageKey = new("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly CatalogInputs Root = CatalogInputs.Of("workflow");
    private static readonly CatalogInputs Stage = CatalogInputs.Of("workflow.stage");
    private static readonly CatalogInputs Transition = CatalogInputs.Of("workflow.transition");
    private static readonly CatalogInputs Contract = CatalogInputs.Of("workflow.contract");

    public string Key => "workflow";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A workflow is an object.")];
        if (SlugWorkflowShape.IsSlugShape(root)) return SlugWorkflowShape.Validate(root);   // SCRUM-1255: the redesign workflow of one model (statuses and transitions by slug)
        foreach (var p in root) if (!Root.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a workflow."));
        if (!PermissionSetKind.ModuleName.IsMatch(EntityJson.Str(root["module"]) ?? "")) errors.Add(new("/module", "required", "Def_Err_Required", "module is the module name in PascalCase."));
        if (root["contract"] is { } contract)
        {
            var c = contract as JsonObject ?? [];
            KindChecks.UnknownProperties(c, "/contract", Contract, errors);
            if (string.IsNullOrEmpty(EntityJson.Str(c["objectType"])) || c["actions"] is not JsonArray { Count: > 0 }) errors.Add(new("/contract", "required", "Def_Err_Required", "A contract has its objectType and its actions."));
        }
        var stages = root["stages"] as JsonArray ?? [];
        for (var i = 0; i < stages.Count; i++)
        {
            if (stages[i] is not JsonObject s) continue;
            foreach (var p in s) if (!Stage.Contains(p.Key)) errors.Add(new($"/stages/{i}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a stage."));
            if (!StageKey.IsMatch(EntityJson.Str(s["key"]) ?? "")) errors.Add(new($"/stages/{i}/key", "invalid-key", "Def_Err_Key", "A stage key is small letters, digits and - (it becomes the record's status)."));
            if (string.IsNullOrWhiteSpace(EntityJson.Str(s["name"]))) errors.Add(new($"/stages/{i}/name", "missing-translation", "Def_Err_Translation", "A stage has its English name (name) as well as nameFa."));
            if (string.IsNullOrWhiteSpace(EntityJson.Str(s["nameFa"]))) errors.Add(new($"/stages/{i}/nameFa", "missing-translation", "Def_Err_Translation", "A stage has its Persian name (nameFa) as well as name."));
            // SCRUM-767: a strategy the engine does not know was found only when the workflow was installed on SQL Server, and the workflow was then left out
            if (s.ContainsKey("approvalStrategy") && !PEMS.WorkflowPlatform.Services.ApprovalOutcome.Strategies.Contains(EntityJson.Str(s["approvalStrategy"]) ?? ""))
                errors.Add(new($"/stages/{i}/approvalStrategy", "unknown-value", "Def_Err_Type", "approvalStrategy is one of " + string.Join(", ", PEMS.WorkflowPlatform.Services.ApprovalOutcome.Strategies.Order(StringComparer.Ordinal)) + "."));
        }
        var transitions = root["transitions"] as JsonArray ?? [];
        for (var i = 0; i < transitions.Count; i++)
            if (transitions[i] is JsonObject t)
            {
                foreach (var p in t) if (!Transition.Contains(p.Key)) errors.Add(new($"/transitions/{i}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a transition."));
                // SCRUM-1003 (bilingual rule): a button label is given in both languages or not at all
                if (string.IsNullOrWhiteSpace(EntityJson.Str(t["label"])) != string.IsNullOrWhiteSpace(EntityJson.Str(t["labelFa"]))) errors.Add(new($"/transitions/{i}/labelFa", "missing-translation", "Def_Err_Translation", "label (en) and labelFa (fa) are given together."));
            }
        if (errors.Count > 0) return errors;
        var (_, problems) = ShippedWorkflow.Parse(payloadJson);
        errors.AddRange(problems.Select(p => new DefinitionFieldError("", "invalid-workflow", "Def_Err_Type", p)));
        return errors;
    }

    /// <summary>SCRUM-1255: the models the effects of a redesign workflow create records of; the old document refers to nothing.</summary>
    public IReadOnlyList<DefinitionRef> References(string payloadJson)
        => JsonNode.Parse(payloadJson) is JsonObject root && SlugWorkflowShape.IsSlugShape(root) ? SlugWorkflowShape.References(root) : [];

    /// <summary>The module and context of a workflow definition (what the runtime resolves an instance by).</summary>
    public static (string? Module, string? Context) Identity(string payloadJson)
        => JsonNode.Parse(payloadJson) is JsonObject root ? (EntityJson.Str(root["module"]), EntityJson.Str(root["context"])) : (null, null);
}

/// <summary>
/// <c>workflow.start</c>: starts the workflow of a record. Parameters: <c>workflow</c> (the key of a workflow definition), <c>recordType</c>. Values: <c>recordId</c> (or <c>id</c>), usually
/// <c>step:{as}.id</c> of the record.create step before it. The user needs the create (or else edit) permission of the record type; the runtime applies its own rules. Returns <c>instanceId</c>.
/// SCRUM-1250 (ERP round 1): <c>objectType</c>, the name the runtime keeps the record under (a model on a table that already has running instances under its old name; the record type key when
/// left out), and <c>project</c>, a field of the record whose number is the project of the instance (none when left out).
/// </summary>
public sealed class WorkflowStartAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    /// <summary>SCRUM-1350: the parameters <c>module</c> and <c>context</c>, in place of <c>workflow</c>: the names the runtime keeps a workflow under that no definition ships (its tables hold it).</summary>
    public const string Module = "module", Context = "context";

    /// <summary>A workflow named by <see cref="Module"/> and <see cref="Context"/> starts on its explicit active binding only: the refusal without one, else null. (The runtime alone would fall back to
    /// a definition of the same module and category, so a binding an administrator switched off would still start.)</summary>
    public static async Task<ActionOutcome?> UnboundAsync(IWorkflowBindingService bindings, JsonObject? parameters, string objectType, CancellationToken ct)
        => EntityJson.Str(parameters?["workflow"]) is null && await bindings.ResolveAsync(EntityJson.Str(parameters?[Module]) ?? "", objectType, EntityJson.Str(parameters?[Context]) ?? "", null, ct) is null
            ? ActionOutcome.Refused(Msg("The workflow is not configured (no active binding).", "گردش‌کار پیکربندی نشده است (Binding فعال یافت نشد).")) : null;

    /// <summary>The module and context the started workflow is found by: those of the definition <c>workflow</c> names, else the parameters themselves; nulls when neither gives both.</summary>
    private static async Task<(string? Module, string? Context)> NamedAsync(IServiceProvider services, JsonObject? parameters, CancellationToken ct)
    {
        if (EntityJson.Str(parameters?["workflow"]) is not { } key) return (EntityJson.Str(parameters?[Module]), EntityJson.Str(parameters?[Context]));
        var workflow = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("workflow", key, "core", ct);
        return workflow is null ? (null, null) : WorkflowDefinitionKind.Identity(workflow.PayloadJson);
    }

    /// <summary>SCRUM-1283: the gate of the run (the record type and workflow of the parameters, then the type's create or edit right), no row read.</summary>
    private static async Task<(RecordType? Type, string? Module, string? Context, GateResult Gate)> GateAsync(IServiceProvider services, ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(p?["recordType"]), ct);
        var (module, context) = await NamedAsync(services, p, ct);
        if (type is null || module is null || context is null) return (null, null, null, GateResult.Stop(ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."))));
        if (!await RecordAccess.CanWriteAsync(services, type, type.CreatePermission ?? type.EditPermission, invocation.Roles, ct))
            return (null, null, null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
        // SCRUM-1364: bound to the starter (a rule for a permission lets no row of an unbound type through), or under the permission the step names
        if (await RecordAccess.RowsForAsync(services, type, EntityJson.Str(p?[RecordAccess.Permission]), invocation.Roles, ct) is not { } rows)
            return (null, null, null, GateResult.Deny(ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."))));
        return (rows, module, context, GateResult.Pass);
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return !(await GateAsync(scope.ServiceProvider, invocation, ct)).Gate.Denied;
    }

    public string Key => "workflow.start";
    public const string ObjectType = "objectType", Project = "project";

    /// <summary>SCRUM-1350 (ERP round 1): the value <c>participants</c>, role names separated by commas: the participants of the first stage when the workflow leaves them to the start
    /// (a role a rule row named for this record); none = the stage's own setting.</summary>
    public const string Participants = "participants";

    /// <summary>The role names of a <see cref="Participants"/> value, each once (case ignored), or null when it names none. Pure.</summary>
    public static IReadOnlyList<string>? ParticipantsOf(string? value)
        => (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } roles ? roles : null;

    /// <summary>A name the runtime may keep a record under: letters, digits, . and -, a letter first, at most 100.</summary>
    public static bool IsObjectType(string? name) => name is { Length: > 0 and <= 100 } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-');

    /// <summary>The name the runtime keeps the records of <paramref name="typeKey"/> under: <c>objectType</c> of the parameters, else the record type key.</summary>
    public static string ObjectTypeOf(JsonObject? parameters, string typeKey) => EntityJson.Str(parameters?[ObjectType]) is { } named && IsObjectType(named) ? named : typeKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFields.CheckKey(parameters, errors);
        if (parameters?["workflow"] is null && (parameters?[Module] ?? parameters?[Context]) is not null)
        {
            foreach (var name in new[] { Module, Context })
                if (string.IsNullOrWhiteSpace(EntityJson.Str(parameters[name]))) errors.Add(new("/" + name, "required", "Def_Err_Required", "module and context together name a workflow no definition ships."));
        }
        else if (EntityJson.Str(parameters?["workflow"]) is not { } key || !RecordSql.TypeKey.IsMatch(key)) errors.Add(new("/workflow", "required", "Def_Err_Required", "parameters.workflow is the key of a workflow definition."));
        if (parameters?[ObjectType] is { } objectType && !IsObjectType(EntityJson.Str(objectType)))
            errors.Add(new("/" + ObjectType, "wrong-type", "Def_Err_Type", "objectType is the name the runtime keeps the record under: letters, digits, . and -, a letter first, at most 100."));
        RecordAccess.CheckPermission(parameters?[RecordAccess.Permission], "/permission", errors);   // SCRUM-1364
        if (parameters?[Project] is { } project && !RecordSql.IsName(EntityJson.Str(project))) errors.Add(new("/" + Project, "invalid-name", "Def_Err_Key", "project is a field of the record: the project of the instance."));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (!int.TryParse(invocation.Values.GetValueOrDefault("recordId") ?? invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var recordId))
            return ActionOutcome.Refused(Msg("The record is missing.", "رکورد مشخص نیست."));
        using var scope = ActionScope.Open(scopes);
        var (gatedType, gatedModule, gatedContext, gate) = await GateAsync(scope.ServiceProvider, invocation, ct);
        if (gate.Refusal is { } refused) return refused;
        var (type, module, context) = (gatedType!, gatedModule!, gatedContext!);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var row = await RecordFields.RowAsync(db, type, recordId, ct);
        if (row is null || !await RecordRowAccess.CanSeeAsync(db, type, recordId, invocation.Roles, invocation.UserName, ct))   // SCRUM-1005
            return type.NotFound();
        var runtime = scope.ServiceProvider.GetRequiredService<IWorkflowRuntime>();
        var objectType = ObjectTypeOf(invocation.Parameters, type.Key);
        var projectId = EntityJson.Str(invocation.Parameters?[Project]) is { } projectField && type.Field(projectField) is not null ? RecordLookups.Id(row.GetValueOrDefault(projectField)) : null;
        if (await runtime.GetInstanceAsync(objectType, recordId) is { Status: "Running" }) return ActionOutcome.Refused(Msg("The workflow of this record is already running.", "گردش‌کار این رکورد در جریان است."));
        var employeeId = invocation.UserName is null ? null : await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        try
        {
            if (await UnboundAsync(scope.ServiceProvider.GetRequiredService<IWorkflowBindingService>(), invocation.Parameters, objectType, ct) is { } unbound) return unbound;
            var instanceId = await runtime.StartInstanceAsync(module, objectType, recordId, context, projectId, employeeId, ParticipantsOf(invocation.Values.GetValueOrDefault(Participants)));
            return ActionOutcome.Done(null, null, new Dictionary<string, string?> { ["instanceId"] = instanceId.ToString(CultureInfo.InvariantCulture) });
        }
        catch (InvalidOperationException ex) { return ActionOutcome.Refused(TranslatableText.Literal(ex.Message)); }
    }
}

/// <summary>Keeps the <c>status</c> field of a record in step with its workflow (records only: a business object type that is not a record type key is left to its module).</summary>
public sealed class RecordStatusEventSink(IServiceScopeFactory scopes) : IWorkflowEventSink
{
    public async Task OnEventAsync(WorkflowRuntimeEvent evt, CancellationToken ct = default)
    {
        if (!RecordSql.TypeKey.IsMatch(evt.BusinessObjectType) || evt.EventType is not ("StageEntered" or "InstanceCompleted" or "InstanceRejected")) return;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(evt.BusinessObjectType, ct);
        var candidates = type?.Fields.Where(f => f.Type == "status").ToList() ?? [];
        if (candidates.Count == 0) return;
        var field = candidates[0];
        if (candidates.Count > 1)
        {
            var store = scope.ServiceProvider.GetRequiredService<IDefinitionStore>();
            foreach (var c in candidates.Where(c => c.Workflow is not null))
                if (await store.GetPublishedAsync("workflow", c.Workflow!, "core", ct) is { } w && WorkflowDefinitionKind.Identity(w.PayloadJson).Module == evt.Module) { field = c; break; }
        }
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var status = evt.EventType switch
        {
            "InstanceCompleted" => "completed",
            "InstanceRejected" => "rejected",
            _ => await db.WorkflowStages.Where(s => s.WorkflowStageId == evt.StageId).Select(s => s.BusinessStatus ?? s.Name).FirstOrDefaultAsync(ct),
        };
        if (status is null) return;
        var stored = status.Length > 100 ? status[..100] : status;
        // SCRUM-1250: the audit row names the user whose employee took the step (the event knows only the employee)
        var actor = evt.ActorEmployeeId is { } employee ? await db.Users.Where(u => u.EmployeeId == employee).Select(u => u.UserName).FirstOrDefaultAsync(ct) : null;
        await RecordAudit.UpdateAsync(db, type!, $"{RecordSql.Column(type!, field.Name)} = @p0, [UpdatedAtUtc] = SYSUTCDATETIME()", "[Id] = @p1", [stored, evt.BusinessObjectId],
            new Dictionary<string, object?>(StringComparer.Ordinal) { [field.Name] = stored }, actor, ct);
    }
}

/// <summary>
/// SCRUM-1019: the facts of a record behind a workflow: <c>record.{field}</c> for each field of the record type (dates as ISO text). The actor resolver reads a record-field owner from them, and an entry
/// or transition condition may test them. Only record types (a lowercase key the registry knows) are served; other business objects keep their own providers.
/// </summary>
public sealed class RecordWorkflowFacts(RecordTypeRegistry registry, PEMSDbContext db) : IWorkflowBusinessContextProvider
{
    public IReadOnlyCollection<string> SupportedFields => [];

    public bool Supports(string module, string businessObjectType) => RecordSql.TypeKey.IsMatch(businessObjectType ?? "");

    public async Task<IReadOnlyDictionary<string, string?>> GetFactsAsync(string module, string businessObjectType, int businessObjectId, CancellationToken ct = default)
    {
        var facts = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (!db.Database.IsSqlServer()) return facts;   // record tables live on SQL Server only
        if (await registry.GetAsync(businessObjectType, ct) is not { } type || await RecordFields.RowAsync(db, type, businessObjectId, ct) is not { } row) return facts;
        foreach (var f in type.Fields) facts["record." + f.Name] = row.GetValueOrDefault(f.Name) is { } v ? EntityJson.Show(RecordValues.Shown(v)) : null;
        return facts;
    }
}
