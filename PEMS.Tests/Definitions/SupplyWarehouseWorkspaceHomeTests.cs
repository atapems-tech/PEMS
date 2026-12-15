using PEMS.Application.Common;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1331 (W3-S): the operations of the material requisition, store requisition, IRN, MRS import, notification, shell and my-profile areas run from the named-function home with the
/// model, action and permission each had on its deleted *Operations interface (an operation that had no permission keeps none: it checks the signed-in user in its own code, like before).
/// </summary>
public class SupplyWarehouseWorkspaceHomeTests
{
    public static TheoryData<string, string, string?> Operations => new()
    {
        { "MaterialRequisition", "List", "MaterialRequisition.View" },
        { "MaterialRequisition", "Detail", "MaterialRequisition.View" },
        { "MaterialRequisition", "Items", "MaterialRequisition.View" },
        { "MaterialRequisition", "Quotations", "MaterialRequisition.View" },
        { "MaterialRequisition", "Letters", "MaterialRequisition.View" },
        { "MaterialRequisition", "AllQuotations", "MaterialRequisition.View" },
        { "MaterialRequisition", "PartLookup", "MaterialRequisition.Create" },
        { "MaterialRequisition", "Create", "MaterialRequisition.Create" },
        { "MaterialRequisition", "ChangeStatus", "MaterialRequisition.Edit" },
        { "MaterialRequisition", "AddQuotation", "MaterialRequisition.Edit" },
        { "MaterialRequisition", "UpdateQuotationEvaluation", "MaterialRequisition.Edit" },
        { "StoreRequisition", "List", "StoreRequisition.View" },
        { "StoreRequisition", "Detail", "StoreRequisition.View" },
        { "StoreRequisition", "Lines", "StoreRequisition.View" },
        { "StoreRequisition", "History", "StoreRequisition.View" },
        { "StoreRequisition", "Create", "StoreRequisition.Create" },
        { "StoreRequisition", "AddLine", "StoreRequisition.Create" },
        { "StoreRequisition", "Advance", "StoreRequisition.View" },
        { "StoreRequisition", "Reject", "StoreRequisition.View" },
        { "StoreRequisition", "Cancel", "StoreRequisition.View" },
        { "StoreRequisition", "CloseShort", "StoreRequisition.View" },
        { "StoreRequisition", "SetApprovedQuantity", "StoreRequisition.View" },
        { "StoreRequisition", "IssueAll", "StoreRequisition.View" },
        { "StoreRequisition", "IssueLine", "StoreRequisition.View" },
        { "Irn", "List", "IRN.View" },
        { "Irn", "Detail", "IRN.View" },
        { "Irn", "Lines", "IRN.View" },
        { "Irn", "History", "IRN.View" },
        { "Irn", "Dispositions", "IRN.View" },
        { "Irn", "PoLines", "IRN.View" },
        { "Irn", "Osd", "IRN.View" },
        { "Irn", "Vendors", "IRN.Create" },
        { "Irn", "Warehouses", "IRN.Create" },
        { "Irn", "PurchaseOrders", "IRN.Create" },
        { "Irn", "StockMaterials", "IRN.Create" },
        { "Irn", "Create", "IRN.Create" },
        { "Irn", "AddLine", "IRN.Create" },
        { "Irn", "Disposition", "IRN.Edit" },
        { "Irn", "DispositionLines", "IRN.Edit" },
        { "Irn", "Approve", "IRN.Approve" },
        { "Irn", "ReceiveFromPo", "IRN.Create" },
        { "MrsImport", "Upload", "MrsImport.Create" },
        { "MrsImport", "Commit", "MrsImport.Approve" },
        { "MrsImport", "Reject", "MrsImport.Create" },
        { "MrsImport", "CommitByStatus", "MrsImport.Approve" },
        { "MrsImport", "RejectByStatus", "MrsImport.Create" },
        { "Notification", "Inbox", null },
        { "Notification", "MarkRead", null },
        { "Notification", "Dismiss", null },
        { "Notification", "MarkAllRead", null },
        { "Notification", "DismissAll", null },
        { "Notification", "UnreadCount", null },
        { "Notification", "Recent", null },
        { "Shell", "OpenNotification", null },
        { "Shell", "OpenDocument", null },
        { "MyProfile", "Profile", null },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void SCRUM_1331_each_operation_of_the_seven_areas_runs_on_the_home_with_the_permission_it_had(string model, string action, string? permission)
    {
        var operation = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly).Get(model, action);

        Assert.NotNull(operation);
        Assert.Equal(permission, operation!.Permission);
        Assert.StartsWith(EngineRegistrations.FunctionNamespace + ".", operation.ServiceType.Namespace);
        Assert.False(operation.ServiceType.IsInterface);
    }
}
