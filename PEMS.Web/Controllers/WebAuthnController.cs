using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Identity;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The JSON endpoints to register and check a passkey. No biometric data comes here: it hands the options of IWebAuthnService to the browser and
/// passes the signed answer on to be checked.</summary>
[Authorize]
public class WebAuthnController : Controller
{
    private readonly IWebAuthnService _webAuthnService;
    private readonly ICurrentUserService _currentUser;
    private readonly SignInManager<ApplicationUser> _signIn;

    public WebAuthnController(IWebAuthnService webAuthnService, ICurrentUserService currentUser, SignInManager<ApplicationUser> signIn)
    {
        _webAuthnService = webAuthnService;
        _currentUser = currentUser;
        _signIn = signIn;
    }

    [HttpGet]
    public async Task<IActionResult> GetRegistrationOptions()
    {
        if (!_currentUser.UserId.HasValue) return Unauthorized();

        var optionsJson = await _webAuthnService.GetRegistrationOptionsJsonAsync(
            _currentUser.UserId.Value, _currentUser.UserName ?? "user", _currentUser.FullName ?? _currentUser.UserName ?? "User");

        return Content(optionsJson, "application/json");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteRegistration([FromForm] string attestationResponseJson, [FromForm] string? nickname)
    {
        if (!_currentUser.UserId.HasValue) return Unauthorized();

        var (success, error, _) = await _webAuthnService.CompleteRegistrationAsync(
            _currentUser.UserId.Value, attestationResponseJson, nickname);
        // the sign-in is renewed, so the gate of a recovered account opens at once
        if (success && await _signIn.UserManager.GetUserAsync(User) is { } user) await _signIn.RefreshSignInAsync(user);

        return Json(new { success, error });
    }

    [HttpGet]
    public async Task<IActionResult> GetAssertionOptions()
    {
        if (!_currentUser.UserId.HasValue) return Unauthorized();

        var optionsJson = await _webAuthnService.GetAssertionOptionsJsonAsync(_currentUser.UserId.Value);
        if (optionsJson == null) return NotFound(new { error = Say("passkey.noneOfAccount") });

        return Content(optionsJson, "application/json");
    }
}
