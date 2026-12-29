using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// The bar above something that is worked on: its name, how it stands (marks), the parts it has (tabs as links), and what can be done with it.
// The page names the tabs and buttons; the marks and the notice usually come from a data source (bindings.fill).

/// <summary>A short label with a colour: how something stands ("Draft, 3 changes").</summary>
public sealed record StateMark
{
    public required TranslatableText Label { get; init; }
    public Tone Tone { get; init; } = Tone.Neutral;
    /// <summary>Where the mark leads (a local address), for example the list of what is wrong.</summary>
    public string? Url { get; init; }
}

/// <summary>A tab or button of the bar: a local address and an icon; a tab has the key by which the bar knows the one that is open.</summary>
public sealed record StateLink
{
    public required TranslatableText Label { get; init; }
    public required string Url { get; init; }
    public string? Icon { get; init; }
    public string? Key { get; init; }
    /// <summary>The main thing to do: a filled button. Tabs ignore it.</summary>
    public bool Primary { get; init; }
}

/// <summary>One sentence under the bar with an optional link ("Published. Open the page").</summary>
public sealed record StateNotice
{
    public required TranslatableText Text { get; init; }
    public Tone Tone { get; init; } = Tone.Info;
    public string? Url { get; init; }
    public TranslatableText? UrlLabel { get; init; }
}

/// <summary>Inputs of <see cref="PemsStateBar"/>.</summary>
public sealed record StateBarOptions : FrameOptions
{
    public required string Id { get; init; }
    /// <summary>The way to it: links from the top down, over the name.</summary>
    public IReadOnlyList<Crumb> Trail { get; init; } = [];
    public TranslatableText? Title { get; init; }
    public IReadOnlyList<StateMark> Marks { get; init; } = [];
    /// <summary>The name of the row of tabs for a screen reader.</summary>
    public TranslatableText? TabsLabel { get; init; }
    public IReadOnlyList<StateLink> Tabs { get; init; } = [];
    /// <summary>The key of the open tab; the first tab when it names none.</summary>
    public string? OpenTab { get; init; }
    public IReadOnlyList<StateLink> Links { get; init; } = [];
    /// <summary>Nothing waits: the main link stands like the others instead of asking for attention.</summary>
    public bool Settled { get; init; }
    /// <summary>What is seldom needed, folded in a menu at the end.</summary>
    public IReadOnlyList<MenuItem> More { get; init; } = [];
    /// <summary>Buttons that run a stored action, between the links and the main link.</summary>
    public IReadOnlyList<ActionButtonOptions> Buttons { get; init; } = [];
    public StateNotice? Notice { get; init; }
    public AntiforgeryField? Antiforgery { get; init; }
    public string? Css { get; init; }
}
