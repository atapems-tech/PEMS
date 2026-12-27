using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// SCRUM-1010: a layered diagram: boxes in labelled horizontal layers with arrows from one box to another, across or within the layers (a strategy map's
// cause and effect, a process map, a dependency view). The server draws it as SVG (no script, no library), mirrored for a right-to-left reader, with a text
// list of the boxes and their links for a screen reader and for print. The page host fills the nodes and links from permission-checked data sources
// (bindings.diagram); nothing here reads data.

/// <summary>A layer (a row of the diagram), in the order given: its key and its title in fa and en.</summary>
public sealed record DiagramLayer
{
    public required string Key { get; init; }
    public required TranslatableText Title { get; init; }
}

/// <summary>A box: its id, the key of its layer, its label (already in the reader's language), a theme tone and a link.</summary>
public sealed record DiagramNode
{
    public required string Id { get; init; }
    public required string Layer { get; init; }
    public required string Label { get; init; }
    /// <summary>success, info, warning, danger, primary or secondary; none is the neutral box.</summary>
    public string? Tone { get; init; }
    public string? Url { get; init; }
}

/// <summary>An arrow from one box to another, with an optional label.</summary>
public sealed record DiagramLink
{
    public required string From { get; init; }
    public required string To { get; init; }
    public string? Label { get; init; }
}

public sealed record LayeredDiagramTexts
{
    public TranslatableText Empty { get; init; } = TranslatableText.Of(("en", "Nothing to show yet"), ("fa", "هنوز چیزی برای نمایش نیست"));
    public TranslatableText Summary { get; init; } = TranslatableText.Of(("en", "The boxes and their links"), ("fa", "جعبه‌ها و پیوندهایشان"));
    public TranslatableText LeadsTo { get; init; } = TranslatableText.Of(("en", "leads to"), ("fa", "منجر می‌شود به"));
}

/// <summary>Inputs of <see cref="PemsLayeredDiagram"/>. A box whose layer is not one of <see cref="Layers"/>, and a link whose ends are not boxes, are left
/// out.</summary>
public sealed record LayeredDiagramOptions : FrameOptions
{
    public required string Id { get; init; }
    public IReadOnlyList<DiagramLayer> Layers { get; init; } = [];
    public IReadOnlyList<DiagramNode> Nodes { get; init; } = [];
    public IReadOnlyList<DiagramLink> Links { get; init; } = [];
    /// <summary>The title of the diagram for a screen reader (the figure's name).</summary>
    public TranslatableText? Title { get; init; }
    public LayeredDiagramTexts Texts { get; init; } = new();
    public string? Css { get; init; }
}
