namespace PEMS.Domain.Entities;

public class InspectionRecord
{
    public int InspectionRecordId { get; set; }

    public int EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public int? ITPLineItemId { get; set; }

    public int? QCDisciplineId { get; set; }
    public QCDiscipline? QCDiscipline { get; set; }

    // نوع بازرسی Thickness, Visual, Vibration...
    public string InspectionType { get; set; } = string.Empty;

    public DateTime InspectionDate { get; set; }

    public string? Inspector { get; set; }

    // نتیجه Acceptable, Reject, Warning
    public string? Result { get; set; }

    // وضعیت تجهیز Good, Fair, Poor
    public string? Condition { get; set; }

    public decimal? MeasurementValue { get; set; }
    public string? MeasurementUnit { get; set; }
    public decimal? LowerLimit { get; set; }
    public decimal? UpperLimit { get; set; }

    public string? Recommendation { get; set; }

    public DateTime? NextInspectionDate { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}