namespace PEMS.Application.DTOs;

public sealed class BreakGlassWindow
{
    public bool IsOpen { get; init; }
    public DateTime? ExpiresAtUtc { get; init; }

    public bool VendorTokenAccepted { get; init; }

    public bool IsReachable => IsOpen || VendorTokenAccepted;
}

public sealed class BreakGlassAdminDto
{
    public int UserId { get; init; }
    public string UserName { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
}

public enum BreakGlassResetStatus
{
    Success,
    WindowClosed,
    TokenInvalid,
    TargetNotFound,
    TargetNotAdmin,
    PasswordRejected,
    AuditFailed
}

public sealed class BreakGlassResetResult
{
    public BreakGlassResetStatus Status { get; init; }

    public string? TemporaryPassword { get; init; }
    public DateTime? ExpiresAtUtc { get; init; }
    public string? TargetUserName { get; init; }
    public bool Succeeded => Status == BreakGlassResetStatus.Success;
}
