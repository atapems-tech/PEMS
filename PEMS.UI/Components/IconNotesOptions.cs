using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>A short note: an icon (<c>bi-shield-check</c>), a title and a smaller line under it.</summary>
public sealed record IconNote
{
    public string? Icon { get; init; }
    public required TranslatableText Title { get; init; }
    public TranslatableText? Text { get; init; }
}

/// <summary>SCRUM-1370: inputs of <see cref="PemsIconNotes"/>: a row of short notes with an icon each, under a form or at the foot of a page.</summary>
public sealed record IconNotesOptions : FrameOptions
{
    public required IReadOnlyList<IconNote> Items { get; init; }
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}
