namespace PEMS.Application.DTOs;

/// <summary>The result of making a set of recovery codes.</summary>
public sealed class RecoveryCodeSetResult
{
    public bool Succeeded { get; init; }
    public IReadOnlyList<string> Codes { get; init; } = Array.Empty<string>();
    public DateTime GeneratedAtUtc { get; init; }
    public string? UserName { get; init; }
}

public sealed record RecoveryCodeRedeemRequest(string? UserName, string? Code, string? NewPassword, string? IpAddress);

public enum RecoveryCodeRedeemStatus
{
    Success,

    Rejected,

    LockedOut,

    PasswordRejected
}

public sealed class RecoveryCodeRedeemResult
{
    public RecoveryCodeRedeemStatus Status { get; init; }
    public IReadOnlyList<string> PasswordErrors { get; init; } = Array.Empty<string>();
    public int RemainingCodes { get; init; }
    public bool Succeeded => Status == RecoveryCodeRedeemStatus.Success;
}
