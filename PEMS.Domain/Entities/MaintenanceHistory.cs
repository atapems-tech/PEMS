namespace PEMS.Domain.Entities;

public class MaintenanceHistory
{
    public int MaintenanceHistoryId { get; set; }

    public int EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public int? WorkOrderId { get; set; }

    public WorkOrder? WorkOrder { get; set; }

    public DateTime ExecutionDate { get; set; }

    public string? Finding { get; set; }

    public string? ActionTaken { get; set; }

    public string? Technician { get; set; }

    public decimal? DurationHours { get; set; }

    public decimal? Cost { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}