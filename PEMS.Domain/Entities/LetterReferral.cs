using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class LetterReferral : BaseEntity
{
    public int LetterReferralId { get; set; }

    public int LetterId { get; set; }
    public Letter? Letter { get; set; }

    public int? ReferredToEmployeeId { get; set; }
    public Employee? ReferredToEmployee { get; set; }

    public int? ReferredToDepartmentId { get; set; }
    public Department? ReferredToDepartment { get; set; }

    public string? Instructions { get; set; }

    public DateTime? DueDate { get; set; }

    // Pending, InProgress, Completed (Overdue محاسبه‌شده است: Pending/InProgress + DueDate گذشته)
    public string Status { get; set; } = "Pending";

    public bool IsRead { get; set; }

    public DateTime? ReadDate { get; set; }

    public string? ReferredByName { get; set; }

    public DateTime ReferredDate { get; set; } = DateTime.Now;

    public string? ResponseNote { get; set; }

    public DateTime? CompletedDate { get; set; }

    public int? ReferralLetterId { get; set; }
}
