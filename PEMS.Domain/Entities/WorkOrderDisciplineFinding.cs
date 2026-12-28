namespace PEMS.Domain.Entities;

public class WorkOrderDisciplineFinding
{
    public int WorkOrderDisciplineFindingId { get; set; }

    public int WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }

    public int DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }

    public int CycleNumber { get; set; } = 1;

    // Approve, Comment, Reject
    public string Decision { get; set; } = "Approve";

    public string? Findings { get; set; }

    public string? FailureModeCode { get; set; }
    public string? FailureCauseCode { get; set; }

    public int? RespondedById { get; set; }
    public DateTime RespondedDate { get; set; } = DateTime.Now;
}
