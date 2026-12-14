namespace PEMS.Application.Interfaces;

/// <summary>One line with what was received against it.</summary>
/// <remarks>SCRUM-1325: kept here (it was declared with IPurchaseOrderOperations) because the IRN receipt operations answer with it too.</remarks>
public sealed record PurchaseOrderReceivingRow(int PurchaseOrderLineId, int LineNo, string Description, string Material, string Warehouse, decimal Ordered, decimal Received, decimal InQc, decimal Accepted, decimal OnHold,
    decimal Outstanding, decimal OverReceived, bool InspectionRequired, DateTime? InspectionReleasedAt, string InspectionPlan)
{
    /// <summary>SCRUM-947: the baseline receiving table showed whether a line waits for its inspection release, and refused receipt of a line without a catalogued material.</summary>
    public bool InspectionPending => InspectionRequired && InspectionReleasedAt is null;
    public bool InspectionReleased => InspectionRequired && InspectionReleasedAt is not null;
    public bool CanReceive => !string.IsNullOrEmpty(Material);
    public bool NotCatalogued => !CanReceive;
}
