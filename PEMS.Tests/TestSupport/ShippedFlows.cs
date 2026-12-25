using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>The shipped approval flows, as the definition store serves them.</summary>
public static class ShippedFlows
{
    public const string TechnicalQuery = "documents.technical-query-response";
    public const string Contract = "supply.contract-finalization";
    public const string Permit = "permits.permit-approval";
    public const string WorkOrderReview = "work.work-order-review";
    public const string IrnDisposition = "warehouse.irn-disposition";
    public const string IrnHoldResolution = "warehouse.irn-hold-resolution";
    public const string MaintenanceStrategy = "maintenance.strategy-approval";
    public const string PreProcurement = "supply.pre-procurement";
    public const string PurchaseOrderApproval = "supply.purchase-order-approval";
    public const string WarehouseIntake = "warehouse.warehouse-intake";

    /// <summary>The workflow document a shipped flow gives (its head), as the definition store serves it.</summary>
    public static PublishedDefinition Head(string flow)
    {
        var file = Path.Combine(ShippedDefinitions.Folder, DefinitionSections.Flow, "core", flow + ".json");
        var payload = JsonNode.Parse(File.ReadAllText(file))?["payload"] as JsonObject ?? throw new InvalidOperationException($"The flow {flow} has no payload.");
        var head = DefinitionSections.Head(DefinitionSections.Flow, flow, payload) ?? throw new InvalidOperationException($"The flow {flow} has no workflow head.");
        return new PublishedDefinition(head.Kind, head.Key, "core", 1, head.PayloadJson, "test");
    }
}
