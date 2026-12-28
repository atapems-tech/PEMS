using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>
/// SCRUM-1419: a panel beside what is worked on: a link of the page to one of <see cref="Forms"/> opens that form in the panel instead of a page of its
/// own; what is saved is shown at once, because the parts named in <see cref="Refresh"/> are read again (pems-side-panel.js). An action button inside such
/// a part runs in place too. Without script every link opens its page as before.
/// </summary>
public sealed record SidePanelOptions : FrameOptions
{
    public required string Id { get; init; }
    public required TranslatableText Title { get; init; }
    /// <summary>What the panel says while nothing is chosen: what to do next.</summary>
    public required TranslatableText Empty { get; init; }
    /// <summary>The keys of the forms that open here.</summary>
    public IReadOnlyList<string> Forms { get; init; } = [];
    /// <summary>The ids of the parts of the page a save changes.</summary>
    public IReadOnlyList<string> Refresh { get; init; } = [];
    public SidePanelTexts Texts { get; init; } = new();
    public string? Css { get; init; }
}

public sealed record SidePanelTexts
{
    public TranslatableText Close { get; init; } = TranslatableText.Of(("en", "Close"), ("fa", "بستن"));
    public TranslatableText Discard { get; init; } = TranslatableText.Of(("en", "Leave without saving what you changed?"),
        ("fa", "بدون ذخیره‌ی تغییرات رها شود؟"));
    public TranslatableText Loading { get; init; } = TranslatableText.Of(("en", "Loading…"), ("fa", "در حال بارگذاری…"));
    public TranslatableText Saved { get; init; } = TranslatableText.Of(("en", "Saved."), ("fa", "ذخیره شد."));
    public TranslatableText Failed { get; init; } = TranslatableText.Of(("en", "That failed. Try again, or reload the page."),
        ("fa", "انجام نشد. دوباره تلاش کنید یا صفحه را تازه کنید."));
}
