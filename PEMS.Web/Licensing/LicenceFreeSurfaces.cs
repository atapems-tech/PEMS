namespace PEMS.Web.Licensing;

/// <summary>The one list of addresses that need no licence (plan rows #110, merged #111; Instructions rule 11), as the owner named them on 2 January 2027:
/// sign-in, licence page, first run, help, language, health and the way back of a lost administrator. Everything not matched here is checked. Add an entry
/// only with the owner's agreement.</summary>
public static class LicenceFreeSurfaces
{
    private static readonly string[] Always =
    [
        "/Account", "/WebAuthn",                      // the sign-in, with a password or a passkey
        "/p/license", "/f/license-upload", "/a/license-upload", "/d/license-status",
        "/setup",                                     // the first administrator; afterwards it only leads home
        "/AccountRecovery", "/break-glass",           // an administrator who cannot sign in cannot repair the licence either
        "/p/help", "/p/help-article-view", "/d/help-articles-grid", "/d/help-categories", "/d/help-article-related", "/d/help-article-row", "/x/help-context",
        "/Culture", "/health",
    ];

    /// <summary>The steps of a new installation, until the last one is done.</summary>
    private static readonly string[] FirstRun = ["/first-run", "/server-settings", "/RecoveryCodes"];

    public static bool IsFree(string? path, bool firstRun = false)
        => Starts(Always, path) || firstRun && Starts(FirstRun, path);

    private static bool Starts(string[] addresses, string? path)
        => path is not null && addresses.Any(a => path.Equals(a, StringComparison.OrdinalIgnoreCase) || path.StartsWith(a + "/", StringComparison.OrdinalIgnoreCase));
}
