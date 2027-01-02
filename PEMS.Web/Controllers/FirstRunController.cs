using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Interfaces;
using PEMS.Licensing.Evaluation;
using PEMS.Persistence.Identity;
using PEMS.Web.Configuration;
using PEMS.Web.Definitions;
using PEMS.Web.Licensing;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The steps of a new installation after its administrator: each can be left for later, and the address leads home when all are done.</summary>
[Authorize(Roles = SystemRoles.SystemAdmin)]
[Route("first-run")]
public class FirstRunController(FirstRun run, LicenseStateHolder licence, OwnSettings own, CodePages pages, ILicencePageService licences) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index() => run.Now switch
    {
        FirstRunStep.Licence => await LicenceAsync(),
        FirstRunStep.Settings => Redirect("/server-settings"),
        FirstRunStep.Finish => await Page(FirstRunStep.Finish, "first-run-finish", new() { ["waits"] = own.Waits ? "yes" : "no" }),
        _ => Redirect("/")
    };

    [HttpPost("next/{step}")]
    [ValidateAntiForgeryToken]
    public IActionResult Next(FirstRunStep step)
    {
        run.GoesOn(step);
        return Redirect(run.Now is null ? "/" : SetupGate.Steps);
    }

    private async Task<ViewResult> LicenceAsync()
    {
        var licensed = licence.Current.State is LicenseState.Active or LicenseState.ActiveWarning;
        object[] keys = !licensed && await licences.KeyAsync(HttpContext.RequestAborted) is { Length: > 0 } key ? [new { value = key }] : [];
        return await Page(FirstRunStep.Licence, "first-run-licence", new() { ["licensed"] = licensed ? "yes" : "no" }, new() { ["key"] = new { items = keys } });
    }

    private Task<ViewResult> Page(FirstRunStep step, string page, Dictionary<string, string?> values, Dictionary<string, object>? parts = null)
    {
        Response.Headers.CacheControl = "no-store";
        parts ??= [];
        parts["steps"] = new { steps = run.Shown(step) };
        return pages.ShowAsync(this, page, new CodePageData { Values = values, Parts = parts });
    }
}
