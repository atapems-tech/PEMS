using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Identity;
using PEMS.Web.Definitions;
using PEMS.Web.Licensing;

namespace PEMS.Web.Security;

/// <summary>The account that was made, or why it was not: what the code or the licence said, or what the rules of names and passwords said.</summary>
public sealed record FirstAdministratorResult(CodeAnswer Answer, IReadOnlyList<IdentityError> Errors, ApplicationUser? User = null,
    LicenseFailure Refused = LicenseFailure.None);

/// <summary>Makes the first administrator for whoever <see cref="SetupCode"/> lets in. With a licence file both are made or neither: a refused file leaves no
/// account, a refused account no licence. Every attempt is a security event, without the code, the file and the password.</summary>
public sealed class FirstAdministrator(SetupCode setup, UserManager<ApplicationUser> users, PEMSDbContext db, IServiceProvider services, LicenceChecker licence)
{
    private static readonly SemaphoreSlim One = new(1, 1);   // two posts at once make one account

    /// <summary>False when somebody made an administrator in the meantime, on this server or beside it; the setup ends then.</summary>
    public async Task<bool> IsMissingAsync(CancellationToken ct)
    {
        if (!setup.IsOpen) return false;
        if (!await users.Users.AnyAsync(ct)) return true;
        setup.Closes();
        return false;
    }

    /// <summary>Null when there is an administrator already.</summary>
    /// <param name="code">The setup code as it was typed, where the licence is not checked.</param>
    /// <param name="file">The licence file, where it is.</param>
    public async Task<FirstAdministratorResult?> CreateAsync(string? code, byte[]? file, AdminSeedSettings account, string? ip, CancellationToken ct)
    {
        await One.WaitAsync(ct);
        try
        {
            if (!await IsMissingAsync(ct)) return null;
            var answer = setup.Waits ? CodeAnswer.Wait : setup.ByLicence ? CodeAnswer.Right : setup.Check(code);
            var made = answer != CodeAnswer.Right ? new FirstAdministratorResult(answer, [])
                : await RecordTransaction.RunAsync(db, () => MakeAsync(file, account, ct), m => m.User is not null, ct);
            if (made.User is null) db.ChangeTracker.Clear();   // what was rolled back is not written with the event
            else setup.Closes();
            await RecordAsync(ip, made, ct);
            return made;
        }
        finally { One.Release(); }
    }

    private async Task<FirstAdministratorResult> MakeAsync(byte[]? file, AdminSeedSettings account, CancellationToken ct)
    {
        var (result, user) = await IdentitySeeder.CreateAsync(services, account, account.UserName, mustChangePassword: false);
        if (!result.Succeeded) return new FirstAdministratorResult(CodeAnswer.Right, result.Errors.ToList());
        if (setup.ByLicence && await licence.ApplyAsync(file ?? [], ct) is { Applied: false } refused)
            return new FirstAdministratorResult(setup.Counts(false), [], Refused: refused.Failure);
        return new FirstAdministratorResult(CodeAnswer.Right, [], user);
    }

    private static string? FailureOf(FirstAdministratorResult made) => made switch
    {
        { User: not null } => null,
        { Answer: CodeAnswer.Wait } => RecoveryFailureReasons.RateLimited,
        { Refused: not LicenseFailure.None } => RecoveryFailureReasons.LicenceRefused,
        { Answer: CodeAnswer.Wrong } => RecoveryFailureReasons.InvalidCode,
        _ => RecoveryFailureReasons.PasswordRejected
    };

    private async Task RecordAsync(string? ip, FirstAdministratorResult made, CancellationToken ct)
    {
        var failure = FailureOf(made);
        db.SecurityEvents.Add(new SecurityEvent
        {
            EventType = RecoveryEventTypes.FirstAdministrator,
            Method = setup.ByLicence ? RecoveryMethods.Licence : RecoveryMethods.SetupCode,
            Result = failure is null ? RecoveryResults.Success : RecoveryResults.Failure,
            FailureReason = failure,
            TargetUserId = made.User?.Id,
            TargetUserName = made.User?.UserName,
            IpAddress = RecoveryEventRules.NormalizeIp(ip),
            OccurredAtUtc = Clock.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }
}
