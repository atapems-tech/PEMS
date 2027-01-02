using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Licensing.Formats;
using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.Web.Resources;
using PEMS.Web.Security;
using PEMS.Web.Security.Uploads;

namespace PEMS.Web.Controllers;

/// <summary>The first step of a new installation, on one page: its licence and its administrator in one post. A program that checks no licence asks for the
/// setup code of the server in place of the file. As soon as there is a user the address is not found.</summary>
[AllowAnonymous]
[EnableRateLimiting(RecoveryRateLimiting.PolicyName)]
[Route("setup")]
public class SetupController(SetupCode setup, FirstAdministrator first, FirstRun run, SignInManager<ApplicationUser> signIn, CodePages pages,
    ILicencePageService licences, IUploadGuard guard, IStringLocalizer<SharedResource> texts) : Controller
{
    private const string PageKey = "setup";   // of the screen admin.setup
    private const string Code = "Code", Licence = "Licence";

    /// <summary>The one of the two fields this program does not ask for.</summary>
    private string[] Without => [setup.ByLicence ? Code : Licence];

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) => await first.IsMissingAsync(ct) ? await Page(new Dictionary<string, string?>(), ct) : NotFound();

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [DefinitionUploadPolicy]   // the guard is asked here, so that its answer stands at the field
    public async Task<IActionResult> Index(IFormCollection form, CancellationToken ct)
    {
        if (!await first.IsMissingAsync(ct)) return NotFound();
        var posted = await pages.ReadAsync(PageKey, form, ModelState, Without);
        var file = ModelState.IsValid && setup.ByLicence ? await FileAsync(form.Files.GetFile(Licence)!, ct) : null;
        if (!ModelState.IsValid) return await Page(posted, ct);

        var account = new AdminSeedSettings(posted["UserName"]!.Trim(), posted["Email"]!.Trim(), posted["Password"]!);
        var made = await first.CreateAsync(posted.GetValueOrDefault(Code), file, account, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        if (made is null) return NotFound();
        if (made.User is { } user)
        {
            run.Begins();
            await signIn.SignInAsync(user, isPersistent: false);
            return Redirect(SetupGate.Steps);
        }
        if (made.Answer == CodeAnswer.Wait) ModelState.AddModelError("", Say("setup.wait"));
        else if (made.Refused != LicenseFailure.None) ModelState.AddModelError(Licence, texts["Lic_Fail_" + made.Refused]);
        else if (made.Answer == CodeAnswer.Wrong) ModelState.AddModelError(Code, Say("setup.code.wrong"));
        foreach (var error in made.Errors) ModelState.AddModelError(FieldOf(error.Code), error.Description);
        return await Page(posted, ct);
    }

    private async Task<byte[]?> FileAsync(IFormFile file, CancellationToken ct)
    {
        var check = await guard.CheckAsync(UploadProfile.LicenceFile, file.FileName, file.ContentType, file.Length, file.OpenReadStream, ct);
        if (!check.Ok)
        {
            ModelState.AddModelError(Licence, FileUploadAction.Reason(check, file.FileName).Resolve(CultureInfo.CurrentUICulture));
            return null;
        }
        using var read = new MemoryStream();
        await file.CopyToAsync(read, ct);
        return read.ToArray();
    }

    private static string Say(string text) => DefaultTexts.Text(text).Resolve(CultureInfo.CurrentUICulture);

    // the codes of Identity name the field: PasswordTooShort, InvalidUserName, DuplicateEmail
    private static string FieldOf(string error) => new[] { "Password", "UserName", "Email" }.FirstOrDefault(f => error.Contains(f, StringComparison.Ordinal)) ?? "";

    // the code, the file and the passwords never go back to the form
    private async Task<ViewResult> Page(IReadOnlyDictionary<string, string?> posted, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        object[] keys = setup.ByLicence && await licences.KeyAsync(ct) is { Length: > 0 } key ? [new { value = key }] : [];
        return await pages.ShowAsync(this, PageKey, new CodePageData
        {
            Values = new Dictionary<string, string?> { ["licence"] = setup.ByLicence ? "yes" : "no" },
            Fields = posted.Where(f => f.Key != Licence).ToDictionary(),
            Without = Without,
            Parts = new Dictionary<string, object> { ["steps"] = new { steps = run.Shown(FirstRunStep.Administrator) }, ["key"] = new { items = keys } }
        });
    }
}
