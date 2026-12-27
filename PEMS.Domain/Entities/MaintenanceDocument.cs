namespace PEMS.Domain.Entities;

public class MaintenanceDocument : Document
{
    public int EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    public int? WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }
}
