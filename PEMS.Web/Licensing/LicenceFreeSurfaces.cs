namespace PEMS.Web.Licensing;

/// <summary>The one allowlist of surfaces that never need a licence (plan rows #110, merged #111; Instructions rule 11). Everything not matched here is
/// checked. Add an entry only with the owner's agreement; the public demo page of the website is a separate deployable and is not part of this
/// product.</summary>
public static class LicenceFreeSurfaces
{
    private static readonly string[] Prefixes =
    {
        "/Account",          // login, logout, passkeys: an administrator must always be able to sign in and fix the licence
        // The licence page as definitions (page, two forms, their actions, the status rows)
        "/p/license", "/f/license-request", "/f/license-upload", "/a/license-request", "/a/license-upload", "/d/license-status",
        "/p/quick-setup", "/d/quick-setup-grid",       // first-run setup (a definition page)
        "/setup", "/first-run", "/server-settings",     // the administrator of a new installation and the steps after it
        "/AccountRecovery", "/break-glass",            // an administrator who cannot sign in cannot repair the licence either
        "/Culture",          // language switch
        "/health",           // details-free probes used by deploy pipelines (open question Q9 of the design)
    };

    public static bool IsFree(string? path)
    {
        if (string.IsNullOrEmpty(path) || path == "/") return false;
        foreach (var p in Prefixes)
            if (path.Equals(p, StringComparison.OrdinalIgnoreCase) || path.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
