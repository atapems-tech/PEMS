namespace PEMS.Domain.Entities;

public class FailureRecord
{
    public int FailureRecordId { get; set; }

    public int EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public int? WorkOrderId { get; set; }

    public WorkOrder? WorkOrder { get; set; }

    public DateTime FailureDate { get; set; }

    // حالت خرابی Bearing Failure, Leakage, Electrical Fault...
    public string FailureMode { get; set; } = string.Empty;

    public string? FailureCause { get; set; }

    public string? FailureEffect { get; set; }

    public int? FailureModeId { get; set; }
    public FailureMode? FailureModeRef { get; set; }

    public int? FailureCauseId { get; set; }
    public FailureCause? FailureCauseRef { get; set; }

    public string? RootCause { get; set; }

    public string? CorrectiveAction { get; set; }

    public decimal? DowntimeHours { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}