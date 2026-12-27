using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Asset : BaseEntity
{
    public int AssetId { get; set; }

    public int EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public string AssetNumber { get; set; } = string.Empty;

    public string? FunctionalLocation { get; set; }

    // رابطه‌ی واقعی به FunctionalLocation - این همون "فاز بعدی"ای هست که کامنت بالا بهش اشاره می‌کرد.
    public int? FunctionalLocationId { get; set; }
    public FunctionalLocation? FunctionalLocationRef { get; set; }

    // کلاس تعمیراتی Rotating, Static, Electrical...
    public string? MaintenanceClass { get; set; }

    public DateTime? CommissioningDate { get; set; }

    // وضعیت تجهیز Active, Standby, Retired
    public string Status { get; set; } = "Active";

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}