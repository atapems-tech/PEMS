using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PEMS.Persistence.Identity;
using PEMS.Web.Configuration;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The steps of a new installation after its administrator: each can be left for later, and the address leads home when all are done.</summary>
[Authorize(Roles = SystemRoles.SystemAdmin)]
[Route("first-run")]
public class FirstRunController(FirstRun run, OwnSettings own, CodePages pages) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index() => run.Now switch
    {
        FirstRunStep.Settings => Redirect("/server-settings"),
        FirstRunStep.Finish => await Finish(),
        _ => Redirect("/")
    };

    [HttpPost("next/{step}")]
    [ValidateAntiForgeryToken]
    public IActionResult Next(FirstRunStep step)
    {
        run.GoesOn(step);
        return Redirect(run.Now is null ? "/" : SetupGate.Steps);
    }

    private Task<ViewResult> Finish()
    {
        Response.Headers.CacheControl = "no-store";
        return pages.ShowAsync(this, "first-run-finish", new CodePageData
        {
            Values = new Dictionary<string, string?> { ["waits"] = own.Waits ? "yes" : "no" },
            Parts = new Dictionary<string, object> { ["steps"] = new { steps = run.Shown(FirstRunStep.Finish) } }
        });
    }
}
