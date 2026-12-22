namespace PEMS.Application.Interfaces;

/// <summary>عمل‌های ریزدانه‌ی ماژول مجوز «StoreRequisition» (RoleModuleAction).</summary>
public static class StoreRequisitionActions
{
    public const string Module = "StoreRequisition";
    public const string Submit = "Submit";
    public const string Approve = "Approve";
    public const string Reject = "Reject";
    public const string SetApprovedQuantity = "SetApprovedQuantity";
    public const string Reserve = "Reserve";
    public const string Issue = "Issue";
    public const string Close = "Close";
    public const string CloseShort = "CloseShort";
    public const string Cancel = "Cancel";

    public static readonly string[] Sensitive =
        { Submit, Approve, Reject, SetApprovedQuantity, Reserve, Issue, Close, CloseShort, Cancel };
}
