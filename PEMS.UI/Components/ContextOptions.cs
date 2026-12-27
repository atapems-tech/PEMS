using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// B12 (SCRUM-1172): the context content of a page is two registered components. The button sits in the topbar and shows only when the page names a context
// key; the drawer is rendered outside the topbar header (its z-index must not be caught in the header's stacking context). The script
// (shared-context-drawer.js) finds the drawer, its body and the button by the ids and data attributes below and fills the body from the context endpoint.
// The defaults are neutral: the addresses, icons and texts of a product area come from the settings of its module (ModuleSettings, group context), which
// the layout hands to the two facades.

/// <summary>Inputs of <see cref="PemsContextButton"/>.</summary>
public sealed record ContextButtonOptions : FrameOptions
{
    /// <summary>The context key of the page (written as <c>data-context-key</c>); the button is not rendered without one.</summary>
    public string? ContextKey { get; init; }
    /// <summary>The id of the context drawer the button opens.</summary>
    public string Target { get; init; } = "pemsContextDrawer";
    public string Icon { get; init; } = "bi-info-circle";
    public TranslatableText Label { get; init; } = TranslatableText.Of(("en", "Info"), ("fa", "اطلاعات"));
    /// <summary>The tooltip of the button.</summary>
    public TranslatableText Hint { get; init; } = TranslatableText.Of(("en", "Information about this page"), ("fa", "اطلاعات این صفحه"));
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}

/// <summary>Inputs of <see cref="PemsContextDrawer"/>.</summary>
public sealed record ContextDrawerOptions : FrameOptions
{
    /// <summary>The id of the panel; the title is <c>{Id}Label</c> and the body <c>{Id}Body</c>.</summary>
    public string Id { get; init; } = "pemsContextDrawer";
    /// <summary>start or end; none opens it from the reading end (start in a right-to-left language, end otherwise).</summary>
    public DrawerSide? Side { get; init; }
    /// <summary>The endpoint the script asks for the content of a key (<c>?key=</c>); it answers { found, title, summary, content, articleUrl, hasVisual,
    /// relatedArticles: [{ code, title }] }. Empty: the drawer asks nothing.</summary>
    public string ContextUrl { get; init; } = "";
    /// <summary>The address of a related article, <c>{code}</c> replaced by its code (written as <c>data-article-url</c>).</summary>
    public string ArticleUrl { get; init; } = "";
    /// <summary>The page the "browse" link opens when a page has no content yet (empty: no link).</summary>
    public string IndexUrl { get; init; } = "";
    public string Icon { get; init; } = "bi-info-circle";
    public TranslatableText Title { get; init; } = TranslatableText.Of(("en", "Details"), ("fa", "جزئیات"));
    public TranslatableText CloseLabel { get; init; } = TranslatableText.Of(("en", "Close"), ("fa", "بستن"));
    public TranslatableText LoadingLabel { get; init; } = TranslatableText.Of(("en", "Loading..."), ("fa", "در حال بارگذاری..."));
    public TranslatableText NoContentText { get; init; } = TranslatableText.Of(("en", "Nothing is recorded for this page yet."),
        ("fa", "هنوز چیزی برای این صفحه ثبت نشده."));
    public TranslatableText BrowseText { get; init; } = TranslatableText.Of(("en", "Browse all"), ("fa", "مرور همه"));
    public TranslatableText DiagramText { get; init; } = TranslatableText.Of(("en", "View the diagram in the full text"),
        ("fa", "مشاهده‌ی نمودار در متن کامل"));
    public TranslatableText RelatedText { get; init; } = TranslatableText.Of(("en", "Related"), ("fa", "مرتبط"));
    public TranslatableText OpenText { get; init; } = TranslatableText.Of(("en", "Open the full text"), ("fa", "باز کردن متن کامل"));
    public TranslatableText ErrorText { get; init; } = TranslatableText.Of(("en", "Could not load the content."), ("fa", "بارگذاری محتوا ممکن نشد."));
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}

/// <summary>
/// The texts a product area gives the context button and drawer instead of their neutral defaults, by name: <c>title</c>, <c>label</c>, <c>hint</c>,
/// <c>noContent</c>, <c>browse</c>, <c>diagram</c>, <c>related</c>, <c>open</c> and <c>error</c>. The layout builds it from the settings of a module
/// (<c>ModuleSettings</c>, group context).
/// </summary>
public sealed class ContextTexts(IReadOnlyDictionary<string, TranslatableText> items)
{
    public TranslatableText? Get(string name) => items.GetValueOrDefault(name);

    /// <summary>The options with every text this set names applied.</summary>
    public ContextButtonOptions Apply(ContextButtonOptions options)
        => options with { Label = Get("label") ?? options.Label, Hint = Get("hint") ?? options.Hint };

    /// <summary>The options with every text this set names applied.</summary>
    public ContextDrawerOptions Apply(ContextDrawerOptions options) => options with
    {
        Title = Get("title") ?? options.Title, NoContentText = Get("noContent") ?? options.NoContentText,
        BrowseText = Get("browse") ?? options.BrowseText, DiagramText = Get("diagram") ?? options.DiagramText,
        RelatedText = Get("related") ?? options.RelatedText, OpenText = Get("open") ?? options.OpenText, ErrorText = Get("error") ?? options.ErrorText,
    };
}
