namespace PEMS.Domain.Entities;

public class WorkflowTransition
{
    public int WorkflowTransitionId { get; set; }

    public int WorkflowVersionId { get; set; }
    public WorkflowVersion? Version { get; set; }

    public int? FromStageId { get; set; }
    public WorkflowStage? FromStage { get; set; }

    public int? ToStageId { get; set; }
    public WorkflowStage? ToStage { get; set; }

    // نوع اکشنی که این گذار را فعال می‌کند - Approve, Reject, Return, Skip, ...
    public string ActionType { get; set; } = "";

    public string? ConditionExpression { get; set; }

    public int Priority { get; set; }

    public string? RequiredPermission { get; set; }

    public bool ForbidInitiator { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(100)]
    public string? Label { get; set; }
    [System.ComponentModel.DataAnnotations.MaxLength(100)]
    public string? LabelFa { get; set; }
}
