using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class ConditionMonitoringPoint : BaseEntity
{
    public int ConditionMonitoringPointId { get; set; }

    public int EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    public string VariableType { get; set; } = string.Empty;

    public string Tag { get; set; } = string.Empty;

    public string? Unit { get; set; }

    public decimal? AlarmThresholdLow { get; set; }
    public decimal? AlarmThresholdHigh { get; set; }

    public int? EvaluationProfileId { get; set; }
    public EvaluationProfile? EvaluationProfile { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;

}
