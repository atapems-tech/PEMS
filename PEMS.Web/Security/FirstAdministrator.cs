using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Web.Security;

/// <summary>The account that was made, or why it was not: what the code said, or what the rules of names and passwords said.</summary>
public sealed record FirstAdministratorResult(CodeAnswer Code, IReadOnlyList<IdentityError> Errors, ApplicationUser? User = null);

/// <summary>Makes the first administrator for the holder of the <see cref="SetupCode"/>. Every attempt is a security event, without the code and the
/// password.</summary>
public sealed class FirstAdministrator(SetupCode code, UserManager<ApplicationUser> users, PEMSDbContext db, IServiceProvider services)
{
    private static readonly SemaphoreSlim One = new(1, 1);   // two posts at once make one account

    /// <summary>False when somebody made an administrator in the meantime, on this server or beside it; the code ends then.</summary>
    public async Task<bool> IsMissingAsync(CancellationToken ct)
    {
        if (!code.IsOpen) return false;
        if (!await users.Users.AnyAsync(ct)) return true;
        code.Closes();
        return false;
    }

    /// <summary>Null when there is an administrator already.</summary>
    public async Task<FirstAdministratorResult?> CreateAsync(string? typedCode, AdminSeedSettings account, string? ip, CancellationToken ct)
    {
        await One.WaitAsync(ct);
        try
        {
            if (!await IsMissingAsync(ct)) return null;
            var answer = code.Check(typedCode);
            if (answer != CodeAnswer.Right)
            {
                await RecordAsync(ip, answer == CodeAnswer.Wait ? RecoveryFailureReasons.RateLimited : RecoveryFailureReasons.InvalidCode, null, ct);
                return new FirstAdministratorResult(answer, []);
            }
            var (result, user) = await IdentitySeeder.CreateAsync(services, account, account.UserName, mustChangePassword: false);
            if (!result.Succeeded)
            {
                await RecordAsync(ip, RecoveryFailureReasons.PasswordRejected, null, ct);
                return new FirstAdministratorResult(answer, result.Errors.ToList());
            }
            code.Closes();
            await RecordAsync(ip, null, user, ct);
            return new FirstAdministratorResult(answer, [], user);
        }
        finally { One.Release(); }
    }

    private async Task RecordAsync(string? ip, string? failure, ApplicationUser? made, CancellationToken ct)
    {
        db.SecurityEvents.Add(new SecurityEvent
        {
            EventType = RecoveryEventTypes.FirstAdministrator,
            Method = RecoveryMethods.SetupCode,
            Result = failure is null ? RecoveryResults.Success : RecoveryResults.Failure,
            FailureReason = failure,
            TargetUserId = made?.Id,
            TargetUserName = made?.UserName,
            IpAddress = RecoveryEventRules.NormalizeIp(ip),
            OccurredAtUtc = Clock.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }
}
