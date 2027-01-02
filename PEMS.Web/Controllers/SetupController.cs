using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The first step of a new installation: its administrator, for whoever can read the setup code on the server. As soon as there is a user the
/// address is not found.</summary>
[AllowAnonymous]
[EnableRateLimiting(RecoveryRateLimiting.PolicyName)]
[Route("setup")]
public class SetupController(FirstAdministrator first, FirstRun run, SignInManager<ApplicationUser> signIn, CodePages pages) : Controller
{
    private const string PageKey = "setup";   // of the screen admin.setup

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => await first.IsMissingAsync(ct) ? await Page(new Dictionary<string, string?>()) : NotFound();

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(IFormCollection form, CancellationToken ct)
    {
        if (!await first.IsMissingAsync(ct)) return NotFound();
        var posted = await pages.ReadAsync(PageKey, form, ModelState);
        if (!ModelState.IsValid) return await Page(posted);

        var account = new AdminSeedSettings(posted["UserName"]!.Trim(), posted["Email"]!.Trim(), posted["Password"]!);
        var made = await first.CreateAsync(posted["Code"], account, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        if (made is null) return NotFound();
        if (made.User is { } user)
        {
            run.Begins();
            await signIn.SignInAsync(user, isPersistent: false);
            return Redirect(SetupGate.Steps);
        }
        if (made.Code != CodeAnswer.Right)
            ModelState.AddModelError("Code", DefaultTexts.Text(made.Code == CodeAnswer.Wait ? "setup.code.wait" : "setup.code.wrong")
                .Resolve(CultureInfo.CurrentUICulture));
        foreach (var error in made.Errors) ModelState.AddModelError(FieldOf(error.Code), error.Description);
        return await Page(posted);
    }

    // the codes of Identity name the field: PasswordTooShort, InvalidUserName, DuplicateEmail
    private static string FieldOf(string error) => new[] { "Password", "UserName", "Email" }.FirstOrDefault(f => error.Contains(f, StringComparison.Ordinal)) ?? "";

    // the code and the passwords never go back to the form
    private Task<ViewResult> Page(IReadOnlyDictionary<string, string?> posted)
    {
        Response.Headers.CacheControl = "no-store";
        return pages.ShowAsync(this, PageKey, new CodePageData
        {
            Fields = posted,
            Parts = new Dictionary<string, object> { ["steps"] = new { steps = run.Shown(FirstRunStep.Administrator) } }
        });
    }
}
