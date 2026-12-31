using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Services;

/// <summary>The step the three ways of administrator recovery share: MFA is set up anew and the account is unlocked. The authenticator key and the recovery
/// codes of Identity are deleted, the passkeys are switched off (not deleted, the history stays) and MfaEnrollmentRequired is set. The recovery codes of PEMS
/// stay: they belong to the owner of the account, not to the MFA device.</summary>
internal static class AdminMfaReset
{
    private const string UserStoreProvider = "[AspNetUserStore]";
    private const string AuthenticatorKeyToken = "AuthenticatorKey";
    private const string RecoveryCodesToken = "RecoveryCodes";

    /// <summary>Earlier changes on <paramref name="target"/> (such as MustChangePassword) are saved by the same UpdateAsync.</summary>
    public static async Task ApplyAsync(PEMSDbContext ctx, UserManager<ApplicationUser> users, ApplicationUser target, CancellationToken ct)
    {
        target.MfaEnrollmentRequired = true;
        target.TwoFactorEnabled = false;
        Require(await users.UpdateAsync(target));

        Require(await users.SetLockoutEndDateAsync(target, null));
        Require(await users.ResetAccessFailedCountAsync(target));

        Require(await users.RemoveAuthenticationTokenAsync(target, UserStoreProvider, AuthenticatorKeyToken));
        Require(await users.RemoveAuthenticationTokenAsync(target, UserStoreProvider, RecoveryCodesToken));
        var passkeys = await ctx.WebAuthnCredentials.Where(c => c.UserId == target.Id && c.IsActive).ToListAsync(ct);
        foreach (var key in passkeys) key.IsActive = false;
        if (passkeys.Count > 0) await ctx.SaveChangesAsync(ct);
    }

    public static void Require(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException("Identity update failed during admin recovery.");
    }
}
