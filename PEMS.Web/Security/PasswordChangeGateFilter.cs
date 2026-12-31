using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PEMS.Web.Security;

/// <summary>Runs on every request (after the AuthorizeFilter in Program.cs), so a user who must change the password cannot go round it with another address.
/// The whole AccountController is left out, not only ChangePassword: sign-in, sign-out, access denied and forgot password must always open, or the user would
/// be redirected in a circle.</summary>
public class PasswordChangeGateFilter : IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;

        if (user.Identity?.IsAuthenticated != true)
            return Task.CompletedTask;

        if (context.ActionDescriptor is ControllerActionDescriptor controllerAction &&
            controllerAction.ControllerName == "Account")
            return Task.CompletedTask;

        var mustChangePassword = user.Claims
            .FirstOrDefault(c => c.Type == "MustChangePassword")?.Value == "true";

        if (mustChangePassword)
            context.Result = context.HttpContext.Request.Headers.XRequestedWith == "XMLHttpRequest"
                ? new StatusCodeResult(StatusCodes.Status403Forbidden)   // a script would read the other page as the answer of its save
                : new RedirectToActionResult("ChangePassword", "Account", null);

        return Task.CompletedTask;
    }
}
