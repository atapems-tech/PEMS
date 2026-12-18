using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Persistence.Workflow;

// SCRUM-804: the shipped workflows were Workflow/Shipped/*.workflow.json. SCRUM-1250 (U2): they are flows (flow/core) now, shipped by WorkflowDefinitionApplier; only the actor stays.
public static class ShippedWorkflowCatalog
{
    public static readonly WorkflowActor SystemActor = new(null, "System (shipped workflow)");
}
