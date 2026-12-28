using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class WorkflowInstanceStage
{
    public int WorkflowInstanceStageId { get; set; }

    public int WorkflowInstanceId { get; set; }
    public WorkflowInstance? Instance { get; set; }

    public int WorkflowStageId { get; set; }
    public WorkflowStage? Stage { get; set; }

    public int? AssignedToEmployeeId { get; set; }
    public string? AssignedToRole { get; set; }

    // Pending | Approved | Rejected | Skipped | Delegated
    public string Status { get; set; } = "Pending";

    public string? Decision { get; set; }
    public string? Comment { get; set; }

    public DateTime AssignedDate { get; set; } = DateTime.Now;
    public DateTime? ActionDate { get; set; }

    [MaxLength(50)]
    public string? ResolutionState { get; set; }

    public string? ResolutionDetails { get; set; }

    public DateTime? ResolvedDate { get; set; }

    public ICollection<WorkflowInstanceStageCandidate> Candidates { get; set; } = new List<WorkflowInstanceStageCandidate>();

    [Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}
