namespace PEMS.Domain.Entities;

/// <summary>نسخه‌ی مشخصی از یک WorkflowDefinition. طبق سند Baseline: هرگز Instance های در حال اجرا به‌صورت خودکار به نسخه‌ی جدید منتقل نمی‌شوند - فقط
/// Instance های جدید از آخرین نسخه‌ی Published استفاده می‌کنند.</summary>
public class WorkflowVersion
{
    public int WorkflowVersionId { get; set; }

    public int WorkflowDefinitionId { get; set; }
    public WorkflowDefinition? Definition { get; set; }

    public int VersionNumber { get; set; }

    public string Status { get; set; } = "Draft";

    public DateTime? EffectiveDate { get; set; }
    public DateTime? PublishedDate { get; set; }

    public DateTime? ValidatedDate { get; set; }
    public int? ValidatedById { get; set; }
    public DateTime? RetiredDate { get; set; }

    public int? ClonedFromVersionId { get; set; }

    public string? ChangeSummary { get; set; }

    public int? PublishedById { get; set; }
    [System.ComponentModel.DataAnnotations.Timestamp]
    public byte[]? RowVersion { get; set; }

    public ICollection<WorkflowStage> Stages { get; set; } = new List<WorkflowStage>();
    public ICollection<WorkflowTransition> Transitions { get; set; } = new List<WorkflowTransition>();
}
