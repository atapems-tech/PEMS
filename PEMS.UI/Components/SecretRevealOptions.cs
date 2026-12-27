using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

// SCRUM-1370: values the server shows once (a temporary password, a set of one-time codes). The host answers the post itself with the page and no-store
// headers; the component only draws: each value with Copy and Print, and Download when a file name is given. pems-secret-reveal.js works in the browser
// alone, nothing is asked of the server again.

/// <summary>One value: its label (none when the page says what it is) and the value itself; a value of several lines is drawn as a block.</summary>
public sealed record SecretRevealItem
{
    public TranslatableText? Label { get; init; }
    public required string Value { get; init; }
}

/// <summary>Inputs of <see cref="PemsSecretReveal"/>.</summary>
public sealed record SecretRevealOptions : FrameOptions
{
    /// <summary>The warning above the values (they are shown only once).</summary>
    public TranslatableText? Note { get; init; }
    public IReadOnlyList<SecretRevealItem> Items { get; init; } = [];
    /// <summary>The file name of a Download button; none = no such button.</summary>
    public string? Download { get; init; }
    public TranslatableText CopyLabel { get; init; } = TranslatableText.Of(("en", "Copy"), ("fa", "کپی"));
    public TranslatableText CopiedText { get; init; } = TranslatableText.Of(("en", "Copied"), ("fa", "کپی شد"));
    public TranslatableText PrintLabel { get; init; } = TranslatableText.Of(("en", "Print"), ("fa", "چاپ"));
    public TranslatableText DownloadLabel { get; init; } = TranslatableText.Of(("en", "Download"), ("fa", "دانلود"));
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}
