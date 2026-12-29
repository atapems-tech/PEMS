using Microsoft.AspNetCore.Mvc;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Controllers;

/// <summary>A theme a user can choose; its title is an engine text.</summary>
public sealed record ThemeChoice(string Value, string Icon)
{
    public TranslatableText Title => DefaultTexts.Text("theme." + Value);
}

/// <summary>Switches the theme: light, dark or turquoise; any other or older value becomes light (Normalize). It only sets a cookie, which _Layout.cshtml
/// reads on the server, so no unstyled content flashes.</summary>
public class ThemeController : Controller
{
    public const string CookieName = "pems_theme";
    public const string DefaultTheme = "light";

    /// <summary>The one list of themes: the top bar and the command palette offer it.</summary>
    public static readonly IReadOnlyList<ThemeChoice> Themes = [new("light", "bi-sun"), new("dark", "bi-moon-stars"), new("turquoise", "bi-gem")];

    public static string Normalize(string? theme) =>
        Themes.FirstOrDefault(t => t.Value == theme)?.Value ?? DefaultTheme;

    [HttpGet]
    public IActionResult SetTheme(string theme, string returnUrl)
    {
        Response.Cookies.Append(CookieName, Normalize(theme),
            new CookieOptions { Expires = Clock.UtcNow.AddYears(1), IsEssential = true });

        return LocalRedirect(string.IsNullOrEmpty(returnUrl) || !Url.IsLocalUrl(returnUrl) ? "/" : returnUrl);
    }
}
