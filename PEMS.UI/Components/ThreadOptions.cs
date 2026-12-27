using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// SCRUM-339 (#325): the two record-level page parts every Details page repeats: the comments thread (replies, a status per comment, an action per comment
// such as "answer") and the audit trail (who changed which field, from what to what, when). Both only draw: the page, a hydrator or the workflow mapper
// gives them already localized entries; the data of comments and audit stays in its own module.

/// <summary>One comment of a thread; <see cref="Replies"/> are drawn under it, one level deep.</summary>
public sealed record ThreadComment
{
    public required string Author { get; init; }
    public required string Text { get; init; }
    public DateTime When { get; init; }
    /// <summary>A short status badge text ("Open", "Answered"), localized.</summary>
    public string? Status { get; init; }
    /// <summary>success, danger, warning, info or neutral: the colour of the status.</summary>
    public string StatusTone { get; init; } = "neutral";
    /// <summary>The action of this comment (an answer form, a link); the page decides what it does, the thread writes a link to it.</summary>
    public string? ActionLabel { get; init; }
    public string? ActionUrl { get; init; }
    public IReadOnlyList<ThreadComment> Replies { get; init; } = [];
}

/// <summary>Inputs of <see cref="PemsCommentsThread"/>.</summary>
public sealed record CommentsThreadOptions : FrameOptions
{
    public string? Id { get; init; }
    public IReadOnlyList<ThreadComment> Comments { get; init; } = [];
    public required TranslatableText Empty { get; init; }
    public string? Css { get; init; }
    /// <summary>R2 of the Typed Baseline (the baseline conversation view): every message folds to its head line, open at first, with Expand all and
    /// Collapse all above the thread. False keeps the flat thread.</summary>
    public bool Collapsible { get; init; }
    public TranslatableText ExpandAll { get; init; } = TranslatableText.Of(("en", "Expand all"), ("fa", "باز کردن همه"));
    public TranslatableText CollapseAll { get; init; } = TranslatableText.Of(("en", "Collapse all"), ("fa", "بستن همه"));
}
