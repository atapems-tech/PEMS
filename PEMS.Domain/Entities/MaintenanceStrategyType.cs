using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The reference table of the maintenance policies (PM, PDM, CBM, CM, EM, RTF, RCM, …). Not MaintenanceStrategy, which is a record per equipment and failure mode:
/// its free text StrategyType stays, and MaintenanceStrategyTypeId is an optional link to this table.</summary>
public class MaintenanceStrategyType : BaseEntity
{
    public int MaintenanceStrategyTypeId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public string? Description { get; set; }

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
