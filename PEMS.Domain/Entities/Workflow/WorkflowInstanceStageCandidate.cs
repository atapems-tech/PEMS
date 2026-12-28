using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class WorkflowInstanceStageCandidate
{
    public int WorkflowInstanceStageCandidateId { get; set; }

    public int WorkflowInstanceStageId { get; set; }
    public WorkflowInstanceStage? InstanceStage { get; set; }

    public int EmployeeId { get; set; }

    public bool IsSelected { get; set; } = true;

    /// <summary>دلایل واجد شرایط‌بودن (Position/Role/Scope/Commodity) به‌صورت متن کوتاه.</summary>
    [MaxLength(500)]
    public string? Reason { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
