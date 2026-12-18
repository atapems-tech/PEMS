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
