namespace PEMS.Application.DTOs;

public enum AdminResetStatus
{
    Success,
    SelfResetNotAllowed,
    ActorNotAdmin,
    TargetNotFound,
    TargetNotAdmin,
    PasswordRejected,

    AuditFailed
}

public sealed class AdminResetResult
{
    public AdminResetStatus Status { get; init; }

    public string? TemporaryPassword { get; init; }

    public DateTime? ExpiresAtUtc { get; init; }

    public string? TargetUserName { get; init; }

    public bool Succeeded => Status == AdminResetStatus.Success;
}
