namespace PEMS.Persistence.Workflow;

// SCRUM-1250 (U2): the keys the module code starts and finds these platform workflows by. The workflows themselves are flow definitions
// (PEMS.Persistence/Definitions/System/flow/core), shipped at start by WorkflowDefinitionApplier; the C# seeders that built them are deleted.

/// <summary>flow documents.engineering-document-approval.</summary>
public static class EngineeringDocumentFlow
{
    public const string Module = "EngineeringDocument";
    public const string Category = "Approval";

    /// <summary>The IDC participants are disciplines passed at run time as the "role" Discipline:{DisciplineId} (the engine only sees a string).</summary>
    public const string DisciplineRolePrefix = "Discipline:";

    public static string DisciplineRole(int disciplineId) => $"{DisciplineRolePrefix}{disciplineId}";
}

/// <summary>flow vdr.vendor-document-review.</summary>
public static class VdrFlow
{
    public const string Module = "VendorDocument";
    public const string Category = "Review";
}

/// <summary>flow documents.technical-query-response.</summary>
public static class TechnicalQueryFlow
{
    public const string Module = "TechnicalQuery";
    public const string Category = "Response";
}

/// <summary>flow supply.contract-finalization.</summary>
public static class ContractFlow
{
    public const string Module = "Contract";
    public const string Category = "Finalization";
    public const string BusinessObjectType = "Contract";
}

/// <summary>flow permits.permit-approval.</summary>
public static class PermitFlow
{
    public const string Module = "Permit";
    public const string BusinessObjectType = "Permit";
    public const string Category = "PermitApproval";
}

/// <summary>flow work.work-order-review.</summary>
public static class WorkOrderReviewFlow
{
    public const string Module = "WorkOrder";
    public const string Category = "MultiDisciplineReview";
}

/// <summary>flow warehouse.irn-disposition.</summary>
public static class IrnDispositionFlow
{
    public const string Module = "IRN";
    public const string Category = "DispositionApproval";
    public const string BusinessObjectType = "IrnReceiptDisposition";
}

/// <summary>flow warehouse.irn-hold-resolution.</summary>
public static class IrnHoldResolutionFlow
{
    public const string Module = "IRN";
    public const string Category = "HoldResolution";
    public const string BusinessObjectType = "IrnHold";
    public const string StageName = "HoldResolution";
}

/// <summary>flow maintenance.strategy-approval.</summary>
public static class MaintenanceStrategyFlow
{
    public const string Module = "CMMS";
    public const string Category = "StrategyApproval";
    public const string BusinessObjectType = "MaintenanceStrategy";
}

/// <summary>flow quality.ncr-critical-approval.</summary>
public static class NcrApprovalFlow
{
    public const string Module = "NCR";
    public const string Category = "CriticalApproval";
}

/// <summary>flow supply.pre-procurement.</summary>
public static class PreProcurementFlow
{
    public const string Module = "PreProcurement";
    public const string Category = "PreProcurement";
    public const string BusinessObjectType = "ProcurementDemand";
    public const string StageName = "BuyerReview";
}

/// <summary>flow supply.purchase-order-approval.</summary>
public static class PurchaseOrderApprovalFlow
{
    public const string Module = "PurchaseOrder";
    public const string Category = "PurchaseOrderApproval";
    public const string BusinessObjectType = "PurchaseOrder";
    public const string StageName = "Approval";
}

/// <summary>flow warehouse.warehouse-intake.</summary>
public static class WarehouseIntakeFlow
{
    public const string Module = "WarehouseIntake";
    public const string Category = "WarehouseIntake";
    public const string BusinessObjectType = "WorkOrderMaterialIntake";
    public const string StageName = "WarehouseIntake";
}
