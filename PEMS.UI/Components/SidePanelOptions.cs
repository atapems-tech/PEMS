using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>
/// A panel beside what is worked on: a link of the page to one of <see cref="Forms"/> opens that form in the panel instead of a page of its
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
    /// <summary>A save that would lead to another page stays here instead and reads the parts again.</summary>
    public bool Stay { get; init; }
    public SidePanelTexts Texts { get; init; } = new();
    public string? Css { get; init; }
}

public sealed record SidePanelTexts
{
    public TranslatableText Close { get; init; } = DefaultTexts.Text("ui.sidePanel.close");
    public TranslatableText Discard { get; init; } = DefaultTexts.Text("ui.sidePanel.discard");
    public TranslatableText Loading { get; init; } = DefaultTexts.Text("ui.sidePanel.loading");
    public TranslatableText Saved { get; init; } = DefaultTexts.Text("ui.sidePanel.saved");
    /// <summary>Said when a part of the page would change while a changed form stands open.</summary>
    public TranslatableText Unsaved { get; init; } = DefaultTexts.Text("ui.sidePanel.unsaved");
    public TranslatableText Failed { get; init; } = DefaultTexts.Text("ui.sidePanel.failed");
}
