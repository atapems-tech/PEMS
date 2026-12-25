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
