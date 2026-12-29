using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// The languages of the product as a row of choices or a menu; each one sets the language of the visitor (/Culture/SetCulture) and comes back to the page
// it is on.

/// <summary>A language: its culture (<c>fa</c>), what the choice shows and what a screen reader says.</summary>
public sealed record LanguageChoice
{
    public required string Culture { get; init; }
    public required TranslatableText Text { get; init; }
    public TranslatableText? Label { get; init; }
}

/// <summary>Inputs of <see cref="PemsLanguageSwitch"/>.</summary>
public sealed record LanguageSwitchOptions : FrameOptions
{
    public TranslatableText? Label { get; init; }
    public IReadOnlyList<LanguageChoice> Languages { get; init; } =
        [new() { Culture = "en", Text = "English" }, new() { Culture = "fa", Text = "فارسی" }];
    /// <summary><c>menu</c>: an icon that opens the languages as a menu; null or <c>default</c> is the row of choices.</summary>
    public string? Variant { get; init; }
    /// <summary>The path of this site to come back to.</summary>
    public string ReturnUrl { get; init; } = "/";
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}
