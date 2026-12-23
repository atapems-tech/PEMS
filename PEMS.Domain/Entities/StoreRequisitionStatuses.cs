namespace PEMS.Domain.Entities;

/// <summary>
/// وضعیت‌ها و جدول گذار مجاز StoreRequisition (درخواست داخلی کالا / Indent در PEMS). این جدول مرجع واحد است و در لایه‌ی
/// سرویس اعمال می‌شود (نه فقط در Controller): هیچ مسیر دیگری نمی‌تواند وضعیت را بپرد.
/// </summary>
public static class StoreRequisitionStatuses
{
    public const string Draft = "Draft";
    public const string Submitted = "Submitted";
    public const string Approved = "Approved";
    public const string Reserved = "Reserved";
    public const string PartiallyIssued = "PartiallyIssued";
    public const string Issued = "Issued";
    public const string Closed = "Closed";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";
}

public static class MaterialReservationStatuses
{
    public const string Active = "Active";
    public const string PartiallyIssued = "PartiallyIssued";
    public const string FullyIssued = "FullyIssued";
    public const string Released = "Released";
}
