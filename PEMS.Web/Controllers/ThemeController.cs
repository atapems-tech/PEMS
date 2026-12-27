using Microsoft.AspNetCore.Mvc;

namespace PEMS.Web.Controllers;

/// <summary>Switches the theme: light, dark or turquoise; any other or older value becomes light (Normalize). It only sets a cookie, which _Layout.cshtml
/// reads on the server, so no unstyled content flashes.</summary>
public class ThemeController(TimeProvider clock) : Controller
{
    public const string CookieName = "pems_theme";
    public const string DefaultTheme = "light";

    public static readonly string[] AllowedThemes = { "light", "dark", "turquoise" };

    public static string Normalize(string? theme) =>
        theme != null && Array.IndexOf(AllowedThemes, theme) >= 0 ? theme : DefaultTheme;

    [HttpGet]
    public IActionResult SetTheme(string theme, string returnUrl)
    {
        Response.Cookies.Append(CookieName, Normalize(theme),
            new CookieOptions { Expires = clock.GetUtcNow().AddYears(1), IsEssential = true });

        return LocalRedirect(string.IsNullOrEmpty(returnUrl) || !Url.IsLocalUrl(returnUrl) ? "/" : returnUrl);
    }
}
