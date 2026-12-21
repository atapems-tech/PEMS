using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>
/// فضای کاری Task Manager (معادل Space/Project در Jira): صف کار، Backlog، Board و پیشوند کلید وظایف یک واحد سازمانی.
/// دسترسی: اعضای صریح (WorkSpaceMember، توسط SystemAdmin تعریف می‌شوند) + در صورت تنظیم OwnerDepartmentId،
/// کارمندان فعالی که Employee.DepartmentId آن‌ها همان واحد است. هیچ رابطه‌ی سازمانی‌ای حدس زده نمی‌شود و هیچ
/// مدیر/ادمینی به‌صورت ضمنی عضو نیست. Key پس از ساخت تغییرناپذیر است (کلید وظایف موجود به آن وابسته است).
/// </summary>
public class WorkSpace : BaseEntity
{
    public int WorkSpaceId { get; set; }

    /// <summary>پیشوند کلید وظایف (۲ تا ۱۰ حرف بزرگ/رقم، مثلاً MNT)؛ یکتا و تغییرناپذیر.</summary>
    public string Key { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public string? NameFa { get; set; }
    public string? Description { get; set; }

    /// <summary>واحد سازمانی مالک (اختیاری)؛ کارمندان همین واحد عضو ضمنی‌اند.</summary>
    public int? OwnerDepartmentId { get; set; }
    public Department? OwnerDepartment { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<WorkSpaceMember> Members { get; set; } = new List<WorkSpaceMember>();
}

/// <summary>عضویت صریح در فضا. Lead = مدیریت اجرایی فضا (Sprint، ارجاع، بایگانی)؛ تعریف عضو فقط با SystemAdmin.</summary>
public class WorkSpaceMember : BaseEntity
{
    public int WorkSpaceMemberId { get; set; }
    public int WorkSpaceId { get; set; }
    public WorkSpace? WorkSpace { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    /// <summary>Member | Lead</summary>
    public string Role { get; set; } = WorkSpaceMemberRoles.Member;

    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}

public static class WorkSpaceMemberRoles
{
    public const string Member = "Member";
    public const string Lead = "Lead";
}

/// <summary>ناظر وظیفه (مخاطب اعلان‌ها). ناظر بودن دسترسی دیدن همان وظیفه را می‌دهد، نه بیشتر.</summary>
public class WorkItemWatcher
{
    public int WorkItemWatcherId { get; set; }
    public int TaskItemId { get; set; }
    public TaskItem? TaskItem { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
