using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Workflow;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1250 (U2): installs shipped flow definitions into a test database the way the start does (<see cref="WorkflowDefinitionApplier.ApplyAsync"/>: the flow's workflow
/// head, its business statuses, the same shipper and check). It replaces the deleted workflow seeders in the tests that set up a workflow.
/// </summary>
public static class ShippedFlows
{
    public const string EngineeringDocument = "documents.engineering-document-approval";
    public const string Vdr = "vdr.vendor-document-review";
    public const string TechnicalQuery = "documents.technical-query-response";
    public const string Contract = "supply.contract-finalization";
    public const string Permit = "permits.permit-approval";
    public const string WorkOrderReview = "work.work-order-review";
    public const string IrnDisposition = "warehouse.irn-disposition";
    public const string IrnHoldResolution = "warehouse.irn-hold-resolution";
    public const string MaintenanceStrategy = "maintenance.strategy-approval";
    public const string NcrApproval = "quality.ncr-critical-approval";
    public const string PreProcurement = "supply.pre-procurement";
    public const string PurchaseOrderApproval = "supply.purchase-order-approval";
    public const string WarehouseIntake = "warehouse.warehouse-intake";

    /// <summary>Ships the flows into the database of <paramref name="services"/>; a flow the applier refuses fails the test.</summary>
    public static async Task ShipAsync(IServiceProvider services, params string[] flows)
    {
        var store = new StubDefinitionStore(flows.Select(Head).ToArray());
        var start = new ServiceCollection().AddSingleton(services.GetRequiredService<PEMSDbContext>()).AddSingleton<IDefinitionStore>(store).BuildServiceProvider();
        var problems = await WorkflowDefinitionApplier.ApplyAsync(start);
        if (problems.Count > 0) throw new InvalidOperationException(string.Join("; ", problems));
    }

    /// <summary>The workflow document a shipped flow gives (its head), as the definition store serves it.</summary>
    public static PublishedDefinition Head(string flow)
    {
        var file = Path.Combine(ShippedDefinitions.Folder, DefinitionSections.Flow, "core", flow + ".json");
        var payload = JsonNode.Parse(File.ReadAllText(file))?["payload"] as JsonObject ?? throw new InvalidOperationException($"The flow {flow} has no payload.");
        var head = DefinitionSections.Head(DefinitionSections.Flow, flow, payload) ?? throw new InvalidOperationException($"The flow {flow} has no workflow head.");
        return new PublishedDefinition(head.Kind, head.Key, "core", 1, head.PayloadJson, "test");
    }
}
