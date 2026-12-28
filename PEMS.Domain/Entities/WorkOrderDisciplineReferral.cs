namespace PEMS.Domain.Entities;

public class WorkOrderDisciplineReferral
{
    public int WorkOrderDisciplineReferralId { get; set; }

    public int WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }

    public int DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public int CycleNumber { get; set; } = 1;

    public int? CreatedById { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
