namespace PEMS.Application.DTOs;

/// <summary>One try to recover an administrator account.</summary>
public sealed record RecoveryAttempt(
    string Method,
    int? TargetUserId,
    string? TargetUserName,
    int? ActorUserId = null,
    string? ActorUserName = null,
    string? IpAddress = null);

public sealed class RecoveryOutcome
{
    public int SecurityEventId { get; init; }
    public int AdminsNotified { get; init; }
}
