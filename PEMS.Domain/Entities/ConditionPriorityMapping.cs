using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class ConditionPriorityMapping : BaseEntity
{
    public int ConditionPriorityMappingId { get; set; }

    // Normal, Warning, Alarm, Critical, NotEvaluated, RequiresEngineeringReview (از CM)، یا Good/Fair/Poor/Reject (از Inspection) - عمداً رشته‌ی آزاد، نه
    // Enum ثابت، چون منابع مختلف (CM/Inspection) واژگان وضعیت متفاوتی دارند.
    public string Condition { get; set; } = string.Empty;

    // Low, Medium, High, Critical - همون مقادیر WorkRequest.Priority/WorkOrder.Priority موجود
    public string Priority { get; set; } = "Medium";

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
