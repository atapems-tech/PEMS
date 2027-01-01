using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using PEMS.Web.Security;

namespace PEMS.Tests.Security;

/// <summary>Who must change the password reaches nothing else: a page leads to the change, a script is refused, so no save is read as done.</summary>
public class PasswordChangeGateTests
{
    [Theory]
    [InlineData(null, typeof(RedirectToActionResult))]
    [InlineData("XMLHttpRequest", typeof(StatusCodeResult))]
    public async Task A_page_is_sent_to_the_change_and_a_script_is_refused(string? requestedWith, Type expected)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("MustChangePassword", "true")], "test")) };
        if (requestedWith is not null) http.Request.Headers.XRequestedWith = requestedWith;
        var context = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), []);

        await new PasswordChangeGateFilter().OnAuthorizationAsync(context);

        Assert.IsType(expected, context.Result);
    }

    [Theory]
    [InlineData(true, "Home", "ManagePasskeys")]
    [InlineData(true, "WebAuthn", null)]     // the registration itself
    [InlineData(true, "Account", null)]
    [InlineData(false, "Home", null)]        // the setting is off until an installation turns it on
    public async Task A_recovered_account_registers_a_passkey_first(bool asked, string controller, string? page)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(PasswordChangeGateFilter.NeedsPasskey, "true")], "test")) };
        var context = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new ControllerActionDescriptor { ControllerName = controller }), []);

        await new PasswordChangeGateFilter(asked).OnAuthorizationAsync(context);

        Assert.Equal(page, (context.Result as RedirectToActionResult)?.ActionName);
    }
}
