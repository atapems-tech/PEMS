namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1023: the modules that are switched off in this installation (setting Definitions:Modules:Disabled in env/*.env, a list of module keys
/// separated by commas or semicolons). A module is a set of definitions whose keys start with the module key (ADR-0017), so a switched-off module
/// is hidden by its key alone: nothing is deleted, and removing the key switches the module on again at the next start.
/// </summary>
public sealed class ModuleSwitch
{
    public const string Setting = "Definitions:Modules:Disabled";

    /// <summary>The link prefixes of the definition routes (page, form, action, data source).</summary>
    private static readonly string[] RoutePrefixes = ["/p/", "/f/", "/a/", "/d/"];

    private readonly string[] _disabled;

    public ModuleSwitch(string? disabled)
    {
        _disabled = (disabled ?? "")
            .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(m => m.ToLowerInvariant())
            .Distinct()
            .ToArray();
    }

    /// <summary>The switched-off module keys, in lower case.</summary>
    public IReadOnlyList<string> Disabled => _disabled;

    public bool Any => _disabled.Length > 0;

    /// <summary>True when the key is a switched-off module key or starts with one followed by a hyphen ("supply" hides "supply-menu", not "supplyx").</summary>
    public bool IsDisabled(string? key)
    {
        if (_disabled.Length == 0 || string.IsNullOrWhiteSpace(key)) return false;
        var k = key.Trim().ToLowerInvariant();
        foreach (var m in _disabled)
            if (k == m || k.StartsWith(m + "-", StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>True when a link points at a definition of a switched-off module (/p/, /f/, /a/, /d/ followed by its key; query and fragment ignored).</summary>
    public bool IsDisabledPath(string? path)
    {
        if (_disabled.Length == 0 || string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Trim();
        var cut = p.IndexOfAny(new[] { '?', '#' });
        if (cut >= 0) p = p[..cut];
        foreach (var prefix in RoutePrefixes)
        {
            var at = p.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            var key = p[(at + prefix.Length)..].Split('/', 2)[0];
            return IsDisabled(Uri.UnescapeDataString(key));
        }
        return false;
    }
}

/// <summary>
/// SCRUM-1023: the runtime read side without the switched-off modules. A definition of such a module is "not found" (pages, forms, actions and data
/// sources answer 404) and is left out of every list, so the menu, help-article, reference-data, permission-set, workflow and record-type appliers
/// do not ship it.
/// </summary>
public sealed class ModuleSwitchDefinitionStore(IDefinitionStore inner, ModuleSwitch modules) : IDefinitionStore
{
    public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
        => modules.IsDisabled(key) ? Task.FromResult<PublishedDefinition?>(null) : inner.GetPublishedAsync(kind, key, appKey, ct);

    public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
    {
        var all = await inner.ListPublishedAsync(kind, appKey, ct);
        return modules.Any ? all.Where(d => !modules.IsDisabled(d.Key)).ToList() : all;
    }
}
