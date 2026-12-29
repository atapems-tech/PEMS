using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>Generic pre-closure or milestone gate checklist card (MOC closure, MDB milestones, QC/NCR gates).</summary>
public sealed record ChecklistCardOptions
{
    public string? Id { get; init; }
    public TranslatableText? Title { get; init; }
    public string Variant { get; init; } = "default";
    public string Size { get; init; } = "md";
    public IReadOnlyList<ChecklistItem> Items { get; init; } = [];
    public TranslatableText? EmptyText { get; init; }
    public string? Css { get; init; }
    public IReadOnlyDictionary<string, object>? Attributes { get; init; }
}

public sealed record ChecklistItem
{
    public TranslatableText Label { get; init; } = "";
    public bool Done { get; init; }
    public TranslatableText? StatusText { get; init; }
    public TranslatableText? Note { get; init; }
    public string? ActionHref { get; init; }
    public TranslatableText? ActionLabel { get; init; }
    public bool Modal { get; init; } = true;
}
