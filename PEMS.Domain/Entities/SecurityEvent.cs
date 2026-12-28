namespace PEMS.Domain.Entities;

/// <summary>A security event of the recovery of an administrator account. Every attempt, successful or not, over any of the three ways (reset by a second
/// administrator, one-time recovery code, break-glass on the server) adds a row. Rows are never edited or deleted, except ForwardedToSiemAt, set after the
/// delivery to the SIEM (null = not sent yet). AuditLog does not replace it: it has no address and no result, and misses failed attempts and ways without a
/// signed-in user. No password, code, token or hash is ever written here.</summary>
public class SecurityEvent
{
    public int SecurityEventId { get; set; }

    public string EventType { get; set; } = string.Empty;

    public string Method { get; set; } = string.Empty;

    public string Result { get; set; } = string.Empty;

    public string? FailureReason { get; set; }

    public int? ActorUserId { get; set; }

    public string? ActorUserName { get; set; }

    public int? TargetUserId { get; set; }

    public string? TargetUserName { get; set; }

    public string? IpAddress { get; set; }

    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ForwardedToSiemAt { get; set; }
}
