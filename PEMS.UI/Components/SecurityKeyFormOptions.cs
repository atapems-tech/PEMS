using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>
/// SCRUM-1370: inputs of <see cref="PemsSecurityKeyForm"/>: registers a security key (fingerprint, face or PIN of the device) for the signed-in user under a name.
/// pems-security-key.js runs the ceremony of webauthn.js, which posts the answer with the antiforgery token; the page opens again when it worked.
/// </summary>
public sealed record SecurityKeyFormOptions : FrameOptions
{
    public required string Id { get; init; }
    public required TranslatableText NameLabel { get; init; }
    public TranslatableText? NamePlaceholder { get; init; }
    public required TranslatableText SubmitLabel { get; init; }
    /// <summary>Shown when the ceremony gave no reason of its own.</summary>
    public required TranslatableText FailedText { get; init; }
    /// <summary>Filled by the page engine.</summary>
    public AntiforgeryField? Antiforgery { get; init; }
    /// <summary>The shared css setting: extra classes after the component's own.</summary>
    public string? Css { get; init; }
}
