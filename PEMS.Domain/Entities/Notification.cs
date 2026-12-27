using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Notification : BaseEntity
{
    public int NotificationId { get; set; }

    public int UserId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public string? LinkUrl { get; set; }

    // Letter, LetterReferral, VDR, Document, ...
    public string? RelatedType { get; set; }

    public int? RelatedId { get; set; }

    public bool IsRead { get; set; }

    public DateTime? ReadDate { get; set; }

    /// <summary>خروج از صندوق فعال - هم Dismiss دستی کاربر و هم Resolve خودکار (وقتی کار مرتبط انجام شد) همین فیلد را پر می‌کنند. رکورد هرگز حذف نمی‌شود
    /// (ردیابی/ممیزی)؛ فقط از لیست فعال پنهان می‌شود. null = فعال.</summary>
    public DateTime? DismissedDate { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
