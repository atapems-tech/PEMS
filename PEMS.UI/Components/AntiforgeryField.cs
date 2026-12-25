namespace PEMS.UI.Components;

/// <summary>The antiforgery field of the current request (name and token); null outside a request.</summary>
public sealed record AntiforgeryField(string Name, string Token);
