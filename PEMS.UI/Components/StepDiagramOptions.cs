using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// SCRUM-1419: a picture of states and the steps between them that is also the way to change them: a click on a box or a step follows its address, the "+"
// of a box adds what comes next, and a line drawn from box to box asks for a new step. Nothing about the places is stored: the picture is worked out from
// the boxes and steps each time (StepDiagramLayout).

/// <summary>A state: its key, its name and a line under it (in the reader's language), a theme tone, and its addresses.</summary>
public sealed record StepBox
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public string? Note { get; init; }
    /// <summary>success, info, warning, danger, primary or secondary; none is the neutral box.</summary>
    public string? Tone { get; init; }
    /// <summary>Where the steps begin; without one the first box is.</summary>
    public bool First { get; init; }
    /// <summary>The end: drawn with a double edge.</summary>
    public bool Final { get; init; }
    public bool Muted { get; init; }
    public string? Url { get; init; }
    /// <summary>Adds what follows this box.</summary>
    public string? AddUrl { get; init; }
    public string? Problem { get; init; }
}

/// <summary>A step: from one box or several to one box, with its name and a line under it.</summary>
public sealed record StepArrow
{
    public required string Key { get; init; }
    public required IReadOnlyList<string> From { get; init; }
    public required string To { get; init; }
    public required string Label { get; init; }
    public string? Note { get; init; }
    public bool Muted { get; init; }
    public string? Url { get; init; }
    public string? Problem { get; init; }
}

public sealed record StepDiagramTexts
{
    public TranslatableText Add { get; init; } = TranslatableText.Of(("en", "Add what comes after"), ("fa", "افزودن آنچه پس از این می‌آید"));
    public TranslatableText Connect { get; init; } = TranslatableText.Of(("en", "Click + for a new box, or drag it to another box for a step between them"),
        ("fa", "برای جعبه‌ی تازه روی + بزنید، یا آن را تا جعبه‌ی دیگری بکشید تا گامی میانشان ساخته شود"));
    public TranslatableText Larger { get; init; } = TranslatableText.Of(("en", "Larger"), ("fa", "بزرگ‌تر"));
    public TranslatableText Smaller { get; init; } = TranslatableText.Of(("en", "Smaller"), ("fa", "کوچک‌تر"));
    public TranslatableText Fit { get; init; } = TranslatableText.Of(("en", "Fit to the page"), ("fa", "اندازه‌ی صفحه"));
    public TranslatableText AsList { get; init; } = TranslatableText.Of(("en", "The same as a list"), ("fa", "همین به‌صورت فهرست"));
}

/// <summary>Inputs of <see cref="PemsStepDiagram"/>. A step whose ends are not boxes is left out of the picture.</summary>
public sealed record StepDiagramOptions : FrameOptions
{
    public required string Id { get; init; }
    public required TranslatableText Title { get; init; }
    public required TranslatableText Empty { get; init; }
    public IReadOnlyList<StepBox> Boxes { get; init; } = [];
    public IReadOnlyList<StepArrow> Steps { get; init; } = [];
    /// <summary>The address that makes a step between two boxes, with <c>{from}</c> and <c>{to}</c>; without it boxes cannot be joined.</summary>
    public string? JoinUrl { get; init; }
    /// <summary>What to do when there is no box yet: a button under <see cref="Empty"/>.</summary>
    public StateLink? Start { get; init; }
    public StepDiagramTexts Texts { get; init; } = new();
    public string? Css { get; init; }
}
