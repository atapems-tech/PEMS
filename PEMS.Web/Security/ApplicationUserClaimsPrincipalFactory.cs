using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using PEMS.Persistence.Identity;

namespace PEMS.Web.Security;

/// <summary>Adds a claim with the full name at sign-in, so the header of the site shows it without a database query.</summary>
public class ApplicationUserClaimsPrincipalFactory
    : UserClaimsPrincipalFactory<ApplicationUser, ApplicationRole>
{
    public ApplicationUserClaimsPrincipalFactory(
        UserManager<ApplicationUser> userManager,
        RoleManager<ApplicationRole> roleManager,
        Microsoft.Extensions.Options.IOptions<IdentityOptions> options)
        : base(userManager, roleManager, options)
    {
    }


    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(
        ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);

        identity.AddClaim(new Claim(
            "FullName",
            string.IsNullOrWhiteSpace(user.FullName) ? user.UserName ?? "" : user.FullName));

        // PasswordChangeGateFilter checks this claim at every request, not only at sign-in. A changed password calls RefreshSignInAsync, which renews the
        // claim.
        identity.AddClaim(new Claim("MustChangePassword", user.MustChangePassword ? "true" : "false"));
        if (user.MfaEnrollmentRequired) identity.AddClaim(new Claim(PasswordChangeGateFilter.NeedsPasskey, "true"));   // until a passkey is registered

        return identity;
    }
}
