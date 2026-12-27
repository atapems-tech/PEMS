using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using PEMS.Persistence.Identity;

namespace PEMS.Web.Security;

/// <summary>
/// SCRUM-1417: an account that is switched off neither signs in nor stays signed in. The validation of the cookie (every
/// <c>Authentication:SecurityStampValidationMinutes</c>) asks <see cref="ValidateSecurityStampAsync"/>; before, only the sign-in page asked whether the
/// account is active.
/// </summary>
public sealed class PemsSignInManager(
    UserManager<ApplicationUser> users,
    IHttpContextAccessor http,
    IUserClaimsPrincipalFactory<ApplicationUser> claims,
    IOptions<IdentityOptions> options,
    ILogger<SignInManager<ApplicationUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<ApplicationUser> confirmation)
    : SignInManager<ApplicationUser>(users, http, claims, options, logger, schemes, confirmation)
{
    public override async Task<bool> CanSignInAsync(ApplicationUser user) => user.IsActive && await base.CanSignInAsync(user);

    public override async Task<ApplicationUser?> ValidateSecurityStampAsync(ClaimsPrincipal? principal)
        => await base.ValidateSecurityStampAsync(principal) is { IsActive: true } user ? user : null;
}
