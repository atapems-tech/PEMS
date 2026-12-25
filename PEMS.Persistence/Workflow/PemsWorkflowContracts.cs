using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Persistence.Definitions;
using PEMS.WorkflowPlatform.Interfaces;
using PEMS.WorkflowPlatform.Services;

namespace PEMS.Persistence.Workflow;

/// <summary>
/// SCRUM-103, SCRUM-766: the contracts of the shipped workflows, read from the <c>contract</c> of their flow definitions:
/// <c>{ "objectType": "Contract", "actions": ["Approve"], "stages": [{ "name": "DisciplineReview", "type": "Parallel" }], "transitions": [{ "from": null, "action": "Start", "to": "DisciplineReview" }],
/// "businessStatus": true, "ownActions": ["Respond"] }</c>. A contract says what the definitions of a module rely on in its workflow: the object type it is started for (the binding key), the actions they
/// run, the stages they read by name and the hand-overs that carry participants. The validator refuses a version that breaks it, so the workflow stays editable in Workflow Management.
/// <c>ownActions</c> are action names of the module beyond the core ones. The shipped files are read, not the store: an edit of the definition cannot loosen its own contract.
/// </summary>
public static class PemsWorkflowContracts
{
    private sealed record Shape(string ObjectType, List<string> Actions, List<Stage>? Stages, List<Transition>? Transitions, bool BusinessStatus, List<string>? OwnActions);
    private sealed record Stage(string Name, string? Type);
    private sealed record Transition(string? From, string Action, string? To);
    private sealed record Shipped(WorkflowModuleContract Contract, IReadOnlyList<string> OwnActions);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<IReadOnlyList<Shipped>> Read = new(() => ShippedDefinitionFiles.OfKind(Path.Combine(AppContext.BaseDirectory, "definitions-system"), "workflow")
        .Select(d => Of(d.Payload)).OfType<Shipped>().ToList());

    public static IReadOnlyList<WorkflowModuleContract> All => Read.Value.Select(s => s.Contract).ToList();

    private static Shipped? Of(JsonObject workflow)
    {
        if (workflow["contract"].Deserialize<Shape>(Options) is not { } c) return null;
        return new Shipped(new WorkflowModuleContract((string)workflow["module"]!, (string)workflow["context"]!, c.ObjectType, c.Actions,
            (c.Stages ?? []).Select(s => new WorkflowStageRequirement(s.Name, s.Type)).ToList(),
            (c.Transitions ?? []).Select(t => new WorkflowTransitionRequirement(t.From, t.Action, t.To)).ToList(), c.BusinessStatus), c.OwnActions ?? []);
    }

    public static IWorkflowModuleContractRegistry CreateRegistry()
    {
        var registry = new WorkflowModuleContractRegistry();
        foreach (var c in All) registry.Register(c);
        return registry;
    }

    /// <summary>The core actions and the <c>ownActions</c> of the shipped workflows (names only, no code runs): one list for the app, the shipper and the tests.</summary>
    public static IWorkflowActionRegistry CreateActionRegistry()
    {
        var registry = new WorkflowActionRegistry();
        foreach (var (contract, actions) in Read.Value)
            foreach (var action in actions)
                registry.RegisterModuleAction(contract.Module, action, WorkflowActionKind.Outcome, "Action of the module");
        return registry;
    }
}
