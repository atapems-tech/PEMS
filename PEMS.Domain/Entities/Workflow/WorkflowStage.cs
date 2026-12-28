namespace PEMS.Domain.Entities;

public class WorkflowStage
{
    public int WorkflowStageId { get; set; }

    public int WorkflowVersionId { get; set; }
    public WorkflowVersion? Version { get; set; }

    public string Name { get; set; } = "";

    public int StageOrder { get; set; }

    public string StageType { get; set; } = "Sequential";

    // نقش مسئول این مرحله (رشته - باید با یکی از نقش‌های سیستم موجود (SystemRoles در PEMS.Persistence)
    // مطابقت داشته باشد؛ عمداً اینجا وابستگی مستقیم به آن پروژه گرفته نشده چون این پروژه باید مستقل بماند)
    public string? ResponsibleRole { get; set; }

    // برای مراحل Parallel: چگونه مرحله «کامل» تلقی می‌شود AllApprovalsRequired | MandatoryRolesOnly | MinimumCount | FirstResponse
    public string ApprovalStrategy { get; set; } = "AllApprovalsRequired";

    public int? MinimumApprovalCount { get; set; }

    public bool IsMandatory { get; set; } = true;
    public bool IsSkippable { get; set; }
    public bool IsDelegatable { get; set; } = true;
    public bool IsEscalatable { get; set; }

    public int? TimeoutHours { get; set; }

    public string? Color { get; set; }
    public string? Icon { get; set; }
    public string? Description { get; set; }

    public int? ResponsibleEmployeeId { get; set; }

    public string? EscalationRole { get; set; }

    public string? NotificationKey { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(200)]
    public string? NameFa { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(50)]
    public string? BusinessStatus { get; set; }

    /// <summary>کلید «مسئولیت» کسب‌وکاری (مثلاً MaintenanceSupervisor). اگر تنظیم شود، بازیگران مجاز هنگام ورود به مرحله توسط Enterprise Actor Resolver از
    /// Position/Role/Scope/Commodity حل و Snapshot می‌شوند؛ ResponsibleRole در این حالت نادیده گرفته می‌شود. این فیلد نقش (Identity Role) نیست.</summary>
    [System.ComponentModel.DataAnnotations.MaxLength(100)]
    public string? ResponsibilityKey { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(500)]
    public string? EntryCondition { get; set; }

    public ICollection<WorkflowTransition> OutgoingTransitions { get; set; } = new List<WorkflowTransition>();
    public ICollection<WorkflowTransition> IncomingTransitions { get; set; } = new List<WorkflowTransition>();
}
