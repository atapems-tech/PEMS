using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>Shared by the three ways to recover an administrator account: reset by another administrator, recovery code, break-glass.</summary>
public interface IRecoveryEventService
{
    Task<RecoveryOutcome> CompleteSuccessAsync(RecoveryAttempt attempt, CancellationToken ct = default);

    Task<int> RecordFailureAsync(RecoveryAttempt attempt, string reason, CancellationToken ct = default);

    /// <summary>A user who forgot the password asks for help: recorded, and told to every active administrator, once an hour for one account. The caller
    /// answers the same in every case, so the answer never says whether the account exists.</summary>
    Task<int> RequestPasswordHelpAsync(string? email, string? ipAddress, CancellationToken ct = default);
}
