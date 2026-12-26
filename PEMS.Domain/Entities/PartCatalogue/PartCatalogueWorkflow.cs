using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>
/// گیرنده‌های هر گام که یک «نقش/جایگاه» است (کارشناس قطعات، واحد Sourcing، ...) یا نقش ویژه‌ی CEO.
/// StepKey = کلید گام، یا "CEO" برای تعیین مدیرعامل (برای قاعده‌ی Skip). موجود نبودن مفهوم مدیرعامل/مدیر مستقیم در
/// مدل سازمانی فعلی PEMS (Employee بدون ManagerId) باعث ساخت این جدول ماژولی شد.
/// </summary>
public class PartCatalogueApproverAssignment : BaseEntity
{
    public int ApproverAssignmentId { get; set; }
    public string StepKey { get; set; } = string.Empty;
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public bool IsActive { get; set; } = true;
}

