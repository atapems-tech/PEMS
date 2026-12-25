using PEMS.UI.Rendering;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.TagHelpers;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using PEMS.UI.Components;

namespace PEMS.UI.TagHelpers;

/// <summary>The Bootstrap classes of the menu, tab and toast frames, computed from the inputs. Plain C#, unit-testable without rendering.</summary>
public static class FrameState
{
    private static string With(string css, string? extra) => string.IsNullOrWhiteSpace(extra) ? css : css + " " + extra.Trim();

    public static string DropdownMenu(bool end, string? extra) => With(end ? "dropdown-menu dropdown-menu-end" : "dropdown-menu", extra);

    /// <summary>kind is tabs (default) or pills.</summary>
    public static string Nav(string? kind, string? extra) => With(string.Equals(kind, "pills", StringComparison.OrdinalIgnoreCase) ? "nav nav-pills" : "nav nav-tabs", extra);

    /// <summary>tone: success, danger, primary, warning, info, secondary, dark, light (the Bootstrap text-bg color of the toast).</summary>
    public static string Toast(string tone, string? extra) => With("toast align-items-center text-bg-" + tone.ToLowerInvariant() + " border-0 show", extra);
}

/// <summary>
/// MVC facade for the dropdown panel: <c>&lt;pems-dropdown-menu end="true" css="p-0"&gt;&lt;li&gt;...&lt;/pems-dropdown-menu&gt;</c> writes <c>&lt;ul class="dropdown-menu dropdown-menu-end p-0"&gt;</c>
/// (<c>as="div"</c> for a panel of free markup). Every other attribute and the content stay as the page wrote them.
/// </summary>
[HtmlTargetElement("pems-dropdown-menu")]
[PemsFacade(UiKeys.DropdownMenu)]
public sealed class PemsDropdownMenuTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("end")] public bool End { get; set; }
    [HtmlAttributeName("css")] public string? Css { get; set; }
    /// <summary>ul (default) or div.</summary>
    [HtmlAttributeName("as")] public string As { get; set; } = "ul";

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var (css, attrs) = ListRender.Page(output);
        await ListRender.Replace<PemsDropdownMenu>(renderer, output, new DropdownMenuOptions { End = End, Css = ListRender.Fold(Css, css), As = As, Attributes = attrs }, await ListRender.Inner(output));
    }
}

/// <summary>MVC facade for the toast frame: <c>&lt;pems-toast tone="success" role="alert" data-bs-delay="5000"&gt;body and close button&lt;/pems-toast&gt;</c>.</summary>
[HtmlTargetElement("pems-toast")]
[PemsFacade(UiKeys.Toast)]
public sealed class PemsToastTagHelper(IPemsComponentRenderer renderer) : TagHelper
{
    [HtmlAttributeName("tone")] public string Tone { get; set; } = "primary";
    [HtmlAttributeName("css")] public string? Css { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var (css, attrs) = ListRender.Page(output);
        await ListRender.Replace<PemsToast>(renderer, output, new ToastOptions { Tone = Tone, Css = ListRender.Fold(Css, css), Attributes = attrs }, await ListRender.Inner(output));
    }
}
