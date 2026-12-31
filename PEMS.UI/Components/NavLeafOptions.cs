using Microsoft.AspNetCore.Components;
using PEMS.Web.Models;

namespace PEMS.UI.Components;

// The nav frames (dropdown panel, toast), the button frame, the chart
// host and the date field as registered components. The classes come from FrameState / ButtonState / ControlState (plain C#, unit
// tested); the page's own class is kept after the component's, every other attribute the page wrote follows in its order.

/// <summary>What every frame component shares: the other attributes the page wrote on the tag. The class the page wrote is folded into the shared
/// <c>css</c> setting by the tag helper.</summary>
public abstract record FrameOptions
{
    public IReadOnlyDictionary<string, object>? Attributes { get; init; }
}

/// <summary>Inputs of <see cref="PemsDropdownMenu"/>: the dropdown panel (a list, or a div for free markup); the page's items are the child content.</summary>
public sealed record DropdownMenuOptions : FrameOptions
{
    public bool End { get; init; }
    public string? Css { get; init; }
    /// <summary>ul (default) or div.</summary>
    public string As { get; init; } = "ul";
}

/// <summary>Inputs of <see cref="PemsToast"/>: the toast frame; body and close button are the child content.</summary>
public sealed record ToastOptions : FrameOptions
{
    public string Tone { get; init; } = "primary";
    public string? Css { get; init; }
}

/// <summary>Inputs of <see cref="PemsButtonFrame"/>: the button classes around the page's own content and attributes (the label-driven button is
/// <see cref="PemsButton"/>).</summary>
public sealed record ButtonFrameOptions : FrameOptions
{
    /// <summary>neutral, primary, danger, success, warning, info, light or dark; "none" when the page passes the colour class in <see cref="Css"/>.</summary>
    public string Tone { get; init; } = "primary";
    public Size Size { get; init; } = Size.Medium;
    public bool Outline { get; init; }
    public string? Css { get; init; }
    public bool Disabled { get; init; }
    /// <summary>button (default), a, label or span.</summary>
    public string As { get; init; } = "button";
    /// <summary>A button with no Bootstrap button classes: only the page's own classes are written (tab links, icon buttons, menu items ...); tone, size
    /// and outline are ignored. No class attribute when there is none.</summary>
    public bool Plain { get; init; }
}

/// <summary>Inputs of <see cref="PemsChart"/>: the chart host (drawn by the Bklit island from <c>data-bk-chart</c>) and its accessible copy of the
/// numbers.</summary>
public sealed record ChartOptions
{
    public BkChartSpec? Spec { get; init; }
}

/// <summary>The hidden input of a Jalali date field: the posted name and the ISO value.</summary>
public sealed record DateHidden
{
    public string Id { get; init; } = "";
    public string? Name { get; init; }
    public string Value { get; init; } = "";
    public bool Disabled { get; init; }
    public string? Form { get; init; }
    /// <summary>The suggestion and the check of the field (pems-field-watch.js), which read the ISO value.</summary>
    public string? Watch { get; init; }
}

/// <summary>Inputs of <see cref="PemsDate"/>: the visible input with every attribute already resolved (native date input, or the text input of the Jalali
/// picker) and, for Jalali, the hidden input.</summary>
public sealed record DateOptions
{
    public IReadOnlyDictionary<string, object>? Attributes { get; init; }
    public DateHidden? Hidden { get; init; }

    /// <summary>A Persian page shows a date in the Jalali calendar, another page in the control of the browser; both post ISO.</summary>
    internal static bool IsJalali => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";

    /// <summary>The Jalali picker and the ISO text it posts under <paramref name="name"/>; <paramref name="more"/> are attributes of the visible input.</summary>
    internal static DateOptions Jalali(string id, string name, string? value, string css, bool time = false, string? watch = null,
        IReadOnlyDictionary<string, object>? more = null)
    {
        var hidden = new DateHidden { Id = id + "-iso", Name = name, Value = DateTimeText.Iso(value, time), Watch = watch };
        var attributes = new Dictionary<string, object>
        {
            ["type"] = "text", ["id"] = id, ["class"] = css, ["value"] = DateTimeText.Jalali(value, time), ["dir"] = "ltr", ["autocomplete"] = "off",
            ["placeholder"] = time ? "1403/01/01 08:00" : "1403/01/01",
            ["data-jdp"] = "", [time ? "data-pems-date-time" : "data-jdp-only-date"] = "", ["data-pems-date-target"] = "#" + hidden.Id
        };
        foreach (var (key, given) in more ?? new Dictionary<string, object>()) attributes[key] = given;
        return new DateOptions { Attributes = attributes, Hidden = hidden };
    }
}

/// <summary>Small helpers the frame components share.</summary>
internal static class FrameMarkup
{
    /// <summary>Class parts joined by one space, each trimmed, empty parts left out.</summary>
    public static string Join(params string?[] parts) => string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    /// <summary>The frame element: class first (the component's classes, then the css setting), then the page's other attributes in their order, then the
    /// content.</summary>
    public static RenderFragment Element(string tag, string css, IReadOnlyDictionary<string, object>? attributes, RenderFragment? content,
        bool disabled = false) => b =>
    {
        b.OpenElement(0, tag);
        if (!string.IsNullOrWhiteSpace(css)) b.AddAttribute(1, "class", css);   // a bare element with no class writes none
        if (attributes is not null) b.AddMultipleAttributes(2, attributes);
        if (disabled) b.AddAttribute(3, "disabled", "disabled");
        if (content is not null) b.AddContent(4, content);
        b.CloseElement();
    };
}

// The bare form control (input). The built-in ASP.NET Core helper still computes the
// model-bound values (name, id, value, validation attributes); the component writes the element.

/// <summary>Inputs of <see cref="PemsInput"/>: a text-like input or a check box / radio / switch input.</summary>
public sealed record InputOptions : FrameOptions
{
    /// <summary>text (default) or check.</summary>
    public string Kind { get; init; } = "text";
    /// <summary>The shared size setting: sm, md (default) or lg.</summary>
    public Size Size { get; init; } = Size.Medium;
    public string? Css { get; init; }
}

// The Bootstrap icon as a registered component.

/// <summary>Inputs of <see cref="PemsIcon"/>: a Bootstrap icon (<c>&lt;i class="bi bi-gear"&gt;</c>); the page's own attributes (aria-hidden, title,
/// data-*) are kept.</summary>
public sealed record IconOptions : FrameOptions
{
    /// <summary>The icon class, e.g. <c>bi-gear</c>.</summary>
    public string? Name { get; init; }
    /// <summary>Other classes the page needs (spacing, colour).</summary>
    public string? Css { get; init; }
}

// The page grid (Bootstrap row and column) as registered components. They write today's classes; the page says "6 columns from md up",
// not "col-md-6". Extra classes the page needs stay in Css.

/// <summary>Inputs of <see cref="PemsRow"/>: a grid row; the columns are the child content.</summary>
public sealed record RowOptions : FrameOptions
{
    /// <summary>Gutter on both axes (g-N), 0 to 5.</summary>
    public string? Gap { get; init; }
    public string? Css { get; init; }
}

/// <summary>Inputs of <see cref="PemsCol"/>: a grid column. Each breakpoint takes a width 1 to 12, "auto", or "" (equal width).</summary>
public sealed record ColOptions : FrameOptions
{
    /// <summary>The width on the smallest screens (col, col-6, col-auto).</summary>
    public string? Span { get; init; }
    public string? Sm { get; init; }
    public string? Md { get; init; }
    public string? Lg { get; init; }
    public string? Xl { get; init; }
    public string? Xxl { get; init; }
    public string? Css { get; init; }
}

// The check / switch row and the page-number pager.

// The page-level wrappers.

/// <summary>Inputs of <see cref="PemsContentCard"/>: the white content panel of a page (<c>content-card</c>); the page's blocks are the child
/// content.</summary>
public sealed record ContentCardOptions : FrameOptions
{
    /// <summary>The element: div (default), section, article or details.</summary>
    public string As { get; init; } = "div";
    public string? Css { get; init; }
}

// The flex layout primitive (toolbars, button rows, label + value rows).

/// <summary>Inputs of <see cref="PemsFlex"/>: a flex container (<c>d-flex</c>); the items are the child content. The page says "space between, centred,
/// wrapping, gap 2", not the Bootstrap class names.</summary>
public sealed record FlexOptions : FrameOptions
{
    /// <summary>The element: div (default), span, li, header, footer, section, h5 or h6.</summary>
    public string As { get; init; } = "div";
    /// <summary>An inline flex container (<c>d-inline-flex</c>).</summary>
    public bool Inline { get; init; }
    /// <summary>column or row (default, writes nothing).</summary>
    public string? Dir { get; init; }
    /// <summary>start, end, center, between or around (<c>justify-content-*</c>).</summary>
    public string? Justify { get; init; }
    /// <summary>start, end, center, baseline or stretch (<c>align-items-*</c>).</summary>
    public string? Align { get; init; }
    public bool Wrap { get; init; }
    /// <summary>Gap between the items, 0 to 5 (<c>gap-N</c>).</summary>
    public string? Gap { get; init; }
    public string? Css { get; init; }
}

// The form element of an MVC page. The built-in form tag helper still computes the action, the method and the antiforgery token; the component
// writes the element.

/// <summary>Inputs of <see cref="PemsFormFrame"/>: the <c>form</c> element with the page's class and attributes (action, method, enctype, id, data-*); the
/// controls and the antiforgery token are the child content. Not the descriptor-driven <c>form</c> component.</summary>
public sealed record FormFrameOptions : FrameOptions
{
    public string? Css { get; init; }
}

/// <summary>Inputs of <see cref="PemsNavLink"/>: a link that goes to another page (<c>a.nav-link</c>), as a tab or pill of a server-side strip (inside
/// <c>li.nav-item</c>) or as a sidebar entry (<c>Item</c> false, <c>Sub</c> for the indented entries). The href is the page's (<c>asp-action</c>,
/// <c>href</c>); the label, icon and badge are the child content.</summary>
public sealed record NavLinkOptions : FrameOptions
{
    /// <summary>Wrap the link in <c>li.nav-item</c> (a tab or pill strip). False for a sidebar entry.</summary>
    public bool Item { get; init; } = true;
    /// <summary>An indented sidebar entry (<c>nav-subitem</c>).</summary>
    public bool Sub { get; init; }
    /// <summary>The current page (<c>active</c>).</summary>
    public bool Active { get; init; }
    public string? Css { get; init; }
}
