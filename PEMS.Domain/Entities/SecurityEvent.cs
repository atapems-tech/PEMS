namespace PEMS.Domain.Entities;

/// <summary>SCRUM-357: a security event of the recovery of an administrator account. Every attempt, successful or not, over any of the three ways (reset by
/// a second administrator, one-time recovery code, break-glass on the server) adds a row. Rows are never edited or deleted, except ForwardedToSiemAt, set
/// after the delivery to the SIEM (SCRUM-212; null = not sent yet). AuditLog does not replace it: it has no address and no result, and misses failed
/// attempts and ways without a signed-in user. No password, code, token or hash is ever written here.</summary>
public class SecurityEvent
{
    public int SecurityEventId { get; set; }

    /// <summary>نوع رویداد؛ مقادیر ثابت در <c>RecoveryEventTypes</c>.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>روش بازیابی؛ مقادیر ثابت در <c>RecoveryMethods</c>.</summary>
    public string Method { get; set; } = string.Empty;

    /// <summary>Success | Failure</summary>
    public string Result { get; set; } = string.Empty;

    /// <summary>دلیل شکست (کد کوتاه، بدون راز)؛ برای موفق null.</summary>
    public string? FailureReason { get; set; }

    /// <summary>انجام‌دهنده؛ برای کد بازیابی و break-glass (بدون ورود) null است.</summary>
    public int? ActorUserId { get; set; }

    public string? ActorUserName { get; set; }

    /// <summary>حساب مدیری که بازیابی روی آن انجام شد (یا تلاش شد)؛ ممکن است ناشناخته باشد.</summary>
    public int? TargetUserId { get; set; }

    public string? TargetUserName { get; set; }

    public string? IpAddress { get; set; }

    /// <summary>زمان وقوع (UTC).</summary>
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>زمان تحویل به SIEM (SCRUM-212)؛ null = در صف ارسال.</summary>
    public DateTime? ForwardedToSiemAt { get; set; }
}
