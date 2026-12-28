using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>One tab: its key, what its button shows and what its panel says about itself.</summary>
public sealed record TabItem
{
    public required string Key { get; init; }
    public required TranslatableText Label { get; init; }
    public string? Icon { get; init; }
    /// <summary>The tab goes away when the lists in it have no rows.</summary>
    public bool HideWhenEmpty { get; init; }
    /// <summary>The tab shows how many rows the lists in it have.</summary>
    public bool ShowCount { get; init; }
    /// <summary>Other attributes of the panel, for the script that fills it.</summary>
    public IReadOnlyDictionary<string, object>? PanelAttributes { get; init; }
}

/// <summary>Inputs of <see cref="PemsTabs"/>: the only tabs of the program. The content of each panel is the child content (pems-dialog.js switches).</summary>
public sealed record TabsOptions : FrameOptions
{
    public required string Id { get; init; }
    public required IReadOnlyList<TabItem> Items { get; init; }
    /// <summary>The key of the tab that is open first; the first tab without one.</summary>
    public string? Open { get; init; }
    /// <summary><c>minimal</c>, or <c>nav</c>: the tab strip of a form (the Bootstrap look). Null or <c>default</c> is the plain look.</summary>
    public string? Variant { get; init; }
    public string? Css { get; init; }
    /// <summary>Classes of the strip and of the box around the panels.</summary>
    public string? ListCss { get; init; }
    public string? PanelsCss { get; init; }
}
