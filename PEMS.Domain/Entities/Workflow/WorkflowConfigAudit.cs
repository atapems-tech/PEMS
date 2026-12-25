namespace PEMS.Domain.Entities;

/// <summary>
/// لاگ ممیزی «پیکربندی» گردش‌کار (ایجاد، Clone، نسخه، ویرایش Draft، Validate، Publish، Binding، ...).
/// کاملاً جدا از WorkflowHistory (که رویدادهای اجرایی Instance را نگه می‌دارد). فقط‌افزودنی است.
/// </summary>
public class WorkflowConfigAudit
{
    public int WorkflowConfigAuditId { get; set; }

    public string Action { get; set; } = "";

    public int? WorkflowDefinitionId { get; set; }
    public int? WorkflowVersionId { get; set; }
    public int? WorkflowBindingId { get; set; }

    public int? ActorUserId { get; set; }
    public string? ActorName { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.Now;

    public string? PreviousState { get; set; }
    public string? CurrentState { get; set; }
    public string? Details { get; set; }
}

public static class WorkflowVersionStatus
{
    public const string Draft = "Draft";
    public const string Validated = "Validated";
    public const string Published = "Published";
    public const string Retired = "Retired";
    public const string Discarded = "Discarded";
}
