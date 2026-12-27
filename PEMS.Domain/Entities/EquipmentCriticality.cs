using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class EquipmentCriticality : BaseEntity
{
    public int EquipmentCriticalityId { get; set; }

    public int EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public string CriticalityClass { get; set; } = string.Empty;

    // سطح ریسک Low, Medium, High
    public string? RiskLevel { get; set; }

    public string? SafetyImpact { get; set; }

    public string? ProductionImpact { get; set; }

    public string? EnvironmentImpact { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}