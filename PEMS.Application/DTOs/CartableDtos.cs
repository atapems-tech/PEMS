namespace PEMS.Application.DTOs;

/// <summary>شمارنده‌های پوشه‌های کارتابل (همه با همان قانون محرمانگی فهرست).</summary>
public class CartableCountsDto
{
    public int Inbox { get; set; }
    public int InboxUnread { get; set; }
    public int Shared { get; set; }
    public int Sent { get; set; }
    public int Drafts { get; set; }
    public int Starred { get; set; }
    public int Archive { get; set; }
    public int Trash { get; set; }
    public int All { get; set; }
    public int Delegated { get; set; }
    /// <summary>تعداد نامه‌ی (قابل‌دیدن) هر برچسب، با احتساب زیرمجموعه‌ها.</summary>
    public Dictionary<int, int> TagCounts { get; set; } = new();
}

/// <summary>اندازه‌ی رشته‌ی گفتگو (نامه + پاسخ‌هایش) برای نمای رشته‌ای.</summary>
public record LetterThreadInfo(int RootLetterId, int Count);

public class LetterThreadMemberDto
{
    public int LetterId { get; set; }
    public int? ParentLetterId { get; set; }
    public int Depth { get; set; }
    public string LetterNumber { get; set; } = "";
    public string Subject { get; set; } = "";
    public string LetterType { get; set; } = "";
    public string Status { get; set; } = "";
    public string? SenderName { get; set; }
    public DateTime LetterDate { get; set; }
    public bool IsCurrent { get; set; }
}

public class CartableOpResult
{
    public bool Success { get; set; }
    public string? ErrorKey { get; set; }
    public int Affected { get; set; }
    public int Id { get; set; }
    public static CartableOpResult Ok(int affected = 1, int id = 0) => new() { Success = true, Affected = affected, Id = id };
    public static CartableOpResult Fail(string key) => new() { Success = false, ErrorKey = key };
}

/// <summary>یک پیام از گردش پیام‌های نامه (نامه‌ی اصلی، پاسخ‌ها و ارجاع‌ها) با متن کامل، به ترتیب زمان.</summary>
public class ConversationMessageDto
{
    public int LetterId { get; set; }
    public int? ParentLetterId { get; set; }
    public string LetterNumber { get; set; } = "";
    public string Subject { get; set; } = "";
    public string? Body { get; set; }
    public DateTime LetterDate { get; set; }
    public DateTime CreatedDate { get; set; }
    public string? SenderName { get; set; }
    public string? SenderTitle { get; set; }
    public string RecipientsSummary { get; set; } = "";
    public string CcSummary { get; set; } = "";
    /// <summary>Original | Reply | Referral</summary>
    public string Kind { get; set; } = "Original";
    public string Status { get; set; } = "";
    public string LetterType { get; set; } = "";
    public string Priority { get; set; } = "Normal";
    public bool IsCurrent { get; set; }
    public int AttachmentsCount { get; set; }
}
