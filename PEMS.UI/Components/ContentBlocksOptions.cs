using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// The pages that only show text (the k6 performance notes, the quick-setup guide, the knowledge-base introduction) are a
// definition, not a view: one generic component renders a list of text blocks the definition writes in both languages. Nothing here reads data; the text is
// escaped, never markup.

/// <summary>A card of a <c>cards</c> block: a Bootstrap icon name (bi-...), a title, a short text and its links (buttons to paths of this site).</summary>
public sealed record ContentCard
{
    public string? Icon { get; init; }
    public required TranslatableText Title { get; init; }
    public TranslatableText? Text { get; init; }
    public IReadOnlyList<ContentLink> Links { get; init; } = [];
}

/// <summary>A button-link of a card: a path of this site and its label (default Open).</summary>
public sealed record ContentLink
{
    public string? Href { get; init; }
    /// <summary>R2 of the Typed Baseline (the baseline "View all" of a summary card): the key of a tab of this page; the link selects that tab
    /// (<c>data-goto-tab</c>) and needs no href.</summary>
    public string? Tab { get; init; }
    public TranslatableText Label { get; init; } = DefaultTexts.Text("ui.contentLink.label");
}

/// <summary>One block: <c>heading</c> (Level 1 to 6), <c>text</c>, <c>alert</c> (Tone info, success, warning or danger, optional Title), <c>list</c>
/// (Items, Ordered), <c>code</c>, <c>link</c> (Href is a path of this site), <c>cards</c> (Cards in Columns per row: 1, 2, 3, 4 or 6) or
/// <c>divider</c>.</summary>
public sealed record ContentBlock
{
    /// <summary>The permission the page of the link asks (Module.Action): the page engine leaves the block out for a user without it. The
    /// server decides again when the page opens.</summary>
    public string? Permission { get; init; }
    /// <summary>An expression over the page and the bound <c>record</c>: the page engine leaves the block out while it does not hold.</summary>
    public string? ShowWhen { get; init; }
    /// <summary>The step of the workflow the link takes, or several with commas: the page engine leaves the block out while the user may take none of them on
    /// the record (the part reads the open ones by its binding <c>openSteps</c>).</summary>
    public string? Step { get; init; }
    /// <summary>Why the link cannot be used now: it is shown disabled, with this text beside it. The page engine gives it for a <see cref="Step"/> that only a
    /// rule of the workflow closes.</summary>
    public string? DeniedReason { get; init; }
    /// <summary>What the block is. Left out, a block with an <see cref="Href"/> is a link, one with a <see cref="Level"/> a heading, any other a
    /// text.</summary>
    public string Type { get => _type ?? (Href is not null ? "link" : _level is not null ? "heading" : "text"); init => _type = value; }
    private readonly string? _type;
    public TranslatableText? Text { get; init; }
    public TranslatableText? Title { get; init; }
    public int Level { get => _level ?? 3; init => _level = value; }
    private readonly int? _level;
    [KnownWords("info success warning danger")]
    public string Tone { get; init; } = "info";
    public bool Ordered { get; init; }
    public IReadOnlyList<TranslatableText> Items { get; init; } = [];
    public string? Href { get; init; }
    public IReadOnlyList<ContentCard> Cards { get; init; } = [];
    public int Columns { get; init; } = 3;
    public string? Css { get; init; }
    /// <summary>A "command" block is a button that runs a page command of pems-actions.js: <c>print</c> or <c>back</c> only.</summary>
    public string? Command { get; init; }
}

/// <summary>Inputs of <see cref="PemsContentBlocks"/>.</summary>
public sealed record ContentBlocksOptions : FrameOptions
{
    public string? Id { get; init; }
    public string? Css { get; init; }
    public IReadOnlyList<ContentBlock> Blocks { get; init; } = [];
    /// <summary>Typed Baseline: null or <c>default</c> draws a run of two or more link blocks as tabs (the baseline module
    /// navigation); <c>buttons</c> draws it as a row of buttons (the baseline quick actions of a report); the root carries it as <c>data-pems-variant</c>,
    /// so <c>strip</c>, <c>minimal</c>, <c>floating-strip</c> (top-end floating pill) and <c>toolbar-strip</c> (docked into the start of the grid toolbar)
    /// are CSS/script variants.</summary>
    public string? Variant { get; init; }
    public TranslatableText Empty { get; init; } = DefaultTexts.Text("ui.contentBlocks.empty");
}
