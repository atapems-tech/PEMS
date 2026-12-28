using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>A button of a card: posts <see cref="Values"/> and the card's key (as <c>rowId</c>) to a stored action, after a question when it has one.</summary>
public sealed record CardButton
{
    public required TranslatableText Label { get; init; }
    public required string Action { get; init; }
    public string? Icon { get; init; }
    public TranslatableText? Confirm { get; init; }
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>();
}

/// <summary>SCRUM-1419: one card: what it is (icon, title, a line under it, marks), where a click leads, what is wrong with it, and its buttons.</summary>
public sealed record CardItem
{
    public required string Key { get; init; }
    public required TranslatableText Title { get; init; }
    public TranslatableText? Subtitle { get; init; }
    public string? Icon { get; init; }
    public string? Url { get; init; }
    public IReadOnlyList<StateMark> Marks { get; init; } = [];
    /// <summary>What is wrong, on the card it belongs to.</summary>
    public TranslatableText? Problem { get; init; }
    /// <summary>No longer in use: shown pale.</summary>
    public bool Muted { get; init; }
    public IReadOnlyList<CardButton> Buttons { get; init; } = [];
}

public sealed record CardListTexts
{
    public TranslatableText Earlier { get; init; } = TranslatableText.Of(("en", "Move earlier"), ("fa", "بردن به پیش"));
    public TranslatableText Later { get; init; } = TranslatableText.Of(("en", "Move later"), ("fa", "بردن به پس"));
    public TranslatableText Drag { get; init; } = TranslatableText.Of(("en", "Drag to change the order"), ("fa", "برای تغییر ترتیب بکشید"));
}

/// <summary>
/// Inputs of <see cref="PemsCardList"/>: cards in their order. With <see cref="MoveUrl"/> (a stored action, <c>/a/{key}</c>) a card is dragged to its place
/// or moved by its two arrow buttons; the action gets <c>rowId</c> (the card's key) and <c>to</c> (its new place, from 0), see pems-card-list.js.
/// A list whose cards lead nowhere and have no buttons is only read, so its order stays.
/// </summary>
public sealed record CardListOptions : FrameOptions
{
    public required string Id { get; init; }
    /// <summary>The name of the list for a screen reader, and its heading when <see cref="ShowHeader"/> is on.</summary>
    public required TranslatableText Label { get; init; }
    public bool ShowHeader { get; init; }
    /// <summary>The cards stand closed under <see cref="Label"/> until it is clicked.</summary>
    public bool Collapsible { get; init; }
    public IReadOnlyList<CardItem> Items { get; init; } = [];
    public required TranslatableText Empty { get; init; }
    public string? MoveUrl { get; init; }
    /// <summary><c>list</c> (one under the other), <c>row</c> (side by side, as the columns of a table) or <c>tiles</c> (as many in a line as fit).</summary>
    public string Layout { get; init; } = "list";
    public CardListTexts Texts { get; init; } = new();
    public AntiforgeryField? Antiforgery { get; init; }
    public string? Css { get; init; }
}
