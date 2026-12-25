using Microsoft.AspNetCore.Mvc;

namespace PEMS.Web.Controllers;

/// <summary>
/// سوییچ تم - طبق Design System (بازبینی معماری، بند ۸).
/// فقط یک Cookie می‌سازد؛ _Layout.cshtml همان لحظه‌ی Render سمت سرور آن را می‌خواند
/// تا هیچ Flash محتوای بدون استایل (FOUC) هنگام تغییر تم رخ ندهد.
///
/// طبق «PEMS Global Three-Theme Design System»: محصول اکنون دقیقاً سه تم قابل‌انتخاب دارد -
/// light/dark/turquoise (فیروزه‌ای ایرانی، امضای بصری اختصاصی PEMS).
/// هر مقدار دیگر یا قدیمی به light برمی‌گردد (Normalize).
/// </summary>
public class ThemeController : Controller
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
            new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true });

        return LocalRedirect(string.IsNullOrEmpty(returnUrl) || !Url.IsLocalUrl(returnUrl) ? "/" : returnUrl);
    }
}
