using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// B12 (SCRUM-1172): the contextual help of a page is two registered components, the markup of the former _ContextualHelpButton.cshtml and
// _ContextualHelpDrawer.cshtml. The button sits in the topbar and shows only when the page names a help key; the drawer is rendered outside the
// topbar header (its z-index must not be caught in the header's stacking context). The help script (shared-contextualhelpdrawer.js) finds the
// drawer, its body and the button by the ids and data attributes below and fills the body from the help-context endpoint.

/// <summary>Inputs of <see cref="PemsHelpButton"/>.</summary>
public sealed record HelpButtonOptions : FrameOptions
{
    /// <summary>The help key of the page (written as <c>data-help-key</c>); the button is not rendered without one.</summary>
    public string? HelpKey { get; init; }
    /// <summary>The id of the help drawer the button opens.</summary>
    public string Target { get; init; } = "pemsHelpDrawer";
    public string Icon { get; init; } = "bi-question-circle";
    public TranslatableText Label { get; init; } = TranslatableText.Of(("en", "Help"), ("fa", "راهنما"));
    /// <summary>The tooltip of the button.</summary>
    public TranslatableText Hint { get; init; } = TranslatableText.Of(("en", "Help for this page"), ("fa", "راهنمای این صفحه"));
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}

/// <summary>Inputs of <see cref="PemsHelpDrawer"/>.</summary>
public sealed record HelpDrawerOptions : FrameOptions
{
    /// <summary>The id of the panel; the title is <c>{Id}Label</c> and the body <c>{Id}Body</c>.</summary>
    public string Id { get; init; } = "pemsHelpDrawer";
    /// <summary>start or end; none opens it from the reading end (start in a right-to-left language, end otherwise).</summary>
    public DrawerSide? Side { get; init; }
    /// <summary>The endpoint the script asks for the help of a key (<c>?key=</c>).</summary>
    public string ContextUrl { get; init; } = "/x/help-context";
    /// <summary>The Help Center the "browse" link opens when a page has no help yet.</summary>
    public string IndexUrl { get; init; } = "/Help";
    public string Icon { get; init; } = "bi-life-preserver";
    public TranslatableText Title { get; init; } = TranslatableText.Of(("en", "Help"), ("fa", "راهنما"));
    public TranslatableText CloseLabel { get; init; } = TranslatableText.Of(("en", "Close"), ("fa", "بستن"));
    public TranslatableText LoadingLabel { get; init; } = TranslatableText.Of(("en", "Loading..."), ("fa", "در حال بارگذاری..."));
    public TranslatableText NoContentText { get; init; } = TranslatableText.Of(("en", "No Help content yet for this page."), ("fa", "هنوز محتوای راهنمایی برای این صفحه ثبت نشده."));
    public TranslatableText BrowseText { get; init; } = TranslatableText.Of(("en", "Browse Help Center"), ("fa", "مرور مرکز راهنما"));
    public TranslatableText DiagramText { get; init; } = TranslatableText.Of(("en", "View diagram in full article"), ("fa", "مشاهده‌ی نمودار در مقاله‌ی کامل"));
    public TranslatableText RelatedText { get; init; } = TranslatableText.Of(("en", "Related"), ("fa", "مرتبط"));
    public TranslatableText OpenText { get; init; } = TranslatableText.Of(("en", "Open full article"), ("fa", "باز کردن مقاله‌ی کامل"));
    public TranslatableText ErrorText { get; init; } = TranslatableText.Of(("en", "Could not load Help content."), ("fa", "بارگذاری محتوای راهنما ممکن نشد."));
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}
