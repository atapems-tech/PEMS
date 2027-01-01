using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PEMS.Web.Security;

/// <summary>Runs on every request (after the AuthorizeFilter in Program.cs), so a user who must change the password cannot go round it with another address.
/// The whole AccountController is left out, not only ChangePassword: sign-in, sign-out, access denied and forgot password must always open, or the user would
/// be redirected in a circle. An account that was recovered registers a new passkey in the same way; <c>Fido2:RequireAfterRecovery</c> = false
/// turns this off for an installation without https, where nobody could pass.</summary>
public class PasswordChangeGateFilter(bool passkeyAfterRecovery = true) : IAsyncAuthorizationFilter
{
    public const string NeedsPasskey = "NeedsPasskey";

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;

        if (user.Identity?.IsAuthenticated != true)
            return Task.CompletedTask;

        var controller = (context.ActionDescriptor as ControllerActionDescriptor)?.ControllerName;
        if (controller == "Account") return Task.CompletedTask;

        var page = user.HasClaim("MustChangePassword", "true") ? "ChangePassword"
            : passkeyAfterRecovery && controller != "WebAuthn" && user.HasClaim(NeedsPasskey, "true") ? "ManagePasskeys" : null;
        if (page is not null)
            context.Result = context.HttpContext.Request.Headers.XRequestedWith == "XMLHttpRequest"
                ? new StatusCodeResult(StatusCodes.Status403Forbidden)   // a script would read the other page as the answer of its save
                : new RedirectToActionResult(page, "Account", null);

        return Task.CompletedTask;
    }
}
