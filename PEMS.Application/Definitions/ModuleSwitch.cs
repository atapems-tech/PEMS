using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The modules that are switched off in this installation, by an administrator or because its licence does not hold them. The list is read from the
/// store at start (after the system seeder, <see cref="Changed"/>) and then again at most every <see cref="Fresh"/>, so a published change shows without a
/// restart.</summary>
public sealed class ModuleSwitch
{
    public const string Kind = "module";

    /// <summary>How long a read list of switched-off modules is used before it is read again.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(30);

    private static readonly (string Prefix, string Kind)[] RoutePrefixes = [("/p/", "page"), ("/f/", "form"), ("/a/", "action"), ("/d/", "data-source")];

    private static readonly string[] SlugKindsOfLinks = [DefinitionSections.Model, DefinitionSections.Screen];

    private const string Component = "component";   // no link opens one; a page draws it by its key

    /// <summary>What a setting name of <c>enabledFrom</c> starts with: a definition may ask a feature switch of the installation, never another
    /// setting.</summary>
    public const string SettingPrefix = "Features:";

    private readonly bool _fixed;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile string[] _disabled = [];
    // what a link opens, and whether its module is off
    private volatile IReadOnlyDictionary<(string Kind, string Key), bool> _opened = new Dictionary<(string, string), bool>();
    private long _readAtTicks;   // UTC ticks of the last read; 0 = read at the next use

    public ModuleSwitch() { }

    /// <summary>Reads a setting of the installation by name, for a module that says <c>enabledFrom</c>.</summary>
    public Func<string, string?>? Setting { get; init; }

    /// <summary>The modules the licence of the installation leaves out; they are treated like switched-off ones.</summary>
    public Func<IEnumerable<string>>? Unlicensed { get; init; }

    /// <summary>A fixed list of switched-off module keys (commas, semicolons or spaces between them), never read from the store: for tests and tools.</summary>
    public ModuleSwitch(string? disabled)
    {
        _fixed = true;
        _disabled = Normalize((disabled ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>Never the system module <c>admin</c>, which defines the system itself (and whose sidebar keys are <c>admin.*</c>).</summary>
    private static string[] Normalize(IEnumerable<string> keys)
        => keys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(m => m.Trim().ToLowerInvariant()).Where(m => m != Slug.AdminModule).Distinct().ToArray();

    /// <summary>The switched-off module keys, in lower case.</summary>
    public IReadOnlyList<string> Disabled => _disabled;

    public bool Any => _disabled.Length > 0;

    /// <summary>The keys of the module definitions that say <c>"enabled": false</c>; a definition without a readable <c>enabled</c> leaves its module on.
    /// <c>enabledFrom</c> names the feature switch the installation used before the module became a definition (<c>"Features:X:Enabled"</c>): while that
    /// setting is exactly true the module is on, so an upgrade keeps it on.</summary>
    public static IReadOnlyList<string> DisabledOf(IEnumerable<PublishedDefinition> modules, Func<string, string?>? setting = null)
        => Normalize(modules.Where(d => JsonNode.Parse(d.PayloadJson) is JsonObject o && Off(o["enabled"])
            && !SwitchedOn(o["enabledFrom"], setting)).Select(d => d.Key));

    public static bool IsSettingName(JsonNode? node) => Str(node) is { } name && name.Length > SettingPrefix.Length
        && name.StartsWith(SettingPrefix, StringComparison.Ordinal);

    private static bool SwitchedOn(JsonNode? name, Func<string, string?>? setting) => setting is not null && IsSettingName(name)
        && bool.TryParse(setting(name!.GetValue<string>()), out var on) && on;

    /// <summary>Reads the module definitions again from <paramref name="store"/> when the list is older than <see cref="Fresh"/> (or after
    /// <see cref="Changed"/>). A fixed list is never read.</summary>
    public async Task RefreshAsync(IDefinitionStore store, CancellationToken ct = default)
    {
        if (_fixed || Clock.UtcNow.Ticks - Interlocked.Read(ref _readAtTicks) < Fresh.Ticks) return;
        await _gate.WaitAsync(ct);
        try
        {
            if (Clock.UtcNow.Ticks - Interlocked.Read(ref _readAtTicks) < Fresh.Ticks) return;
            _disabled = Normalize(DisabledOf(await store.ListPublishedAsync(Kind, "core", ct), Setting).Concat(Unlicensed?.Invoke() ?? []));
            var opened = new Dictionary<(string, string), bool>();
            if (Any)
                foreach (var kind in RoutePrefixes.Select(p => p.Kind).Concat(SlugKindsOfLinks).Append(Component))
                    foreach (var d in await store.ListPublishedAsync(kind, "core", ct))
                        if (d.Module is not null) opened[(kind, d.Key.ToLowerInvariant())] = IsDisabled(d);
            _opened = opened;
            Interlocked.Exchange(ref _readAtTicks, Clock.UtcNow.Ticks);
        }
        finally { _gate.Release(); }
    }

    /// <summary>The module definitions changed (the system seeder shipped them, an administrator published one), or the licence: the next use reads them
    /// again.</summary>
    public void Changed() => Interlocked.Exchange(ref _readAtTicks, 0);

    /// <summary>True when the key is a switched-off module key or starts with one followed by a hyphen ("supply" hides "supply-menu", not "supplyx").</summary>
    public bool IsDisabled(string? key)
    {
        var disabled = _disabled;
        if (disabled.Length == 0 || string.IsNullOrWhiteSpace(key)) return false;
        foreach (var m in disabled)
            if (Owns(m, key)) return true;
        return false;
    }

    /// <summary>True when the module the definition belongs to is switched off, whatever its key starts with; a definition of no container is judged by its
    /// key.</summary>
    public bool IsDisabled(PublishedDefinition definition) => definition.Module is { } module ? _disabled.Contains(module, StringComparer.OrdinalIgnoreCase)
        : IsDisabled(definition.Key);

    /// <summary>The module rule itself: the key belongs to <paramref name="module"/> (lower case) when it is the module key or starts with it and a hyphen or a
    /// dot, any case. <see cref="IsDisabled"/> asks it for every switched-off module; it holds for the system module <c>admin</c> too, which is never switched
    /// off.</summary>
    public static bool Owns(string module, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        var k = key.Trim().ToLowerInvariant();
        return k == module || k.StartsWith(module + "-", StringComparison.Ordinal) || k.StartsWith(module + ".", StringComparison.Ordinal);
    }

    /// <summary>The module rule for a link: the key after <c>/p/ /f/ /a/ /d/</c> (query and fragment ignored), else the module slug of a slug address
    /// (<see cref="ModuleOfAddress"/>).</summary>
    public static string? KeyOfPath(string? path, out bool isSlug)
    {
        isSlug = false;
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim();
        var cut = p.IndexOfAny(new[] { '?', '#' });
        if (cut >= 0) p = p[..cut];
        foreach (var (prefix, _) in RoutePrefixes)
        {
            var at = p.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            return Uri.UnescapeDataString(p[(at + prefix.Length)..].Split('/', 2)[0]);
        }
        isSlug = true;
        return ModuleOfAddress(p);
    }

    /// <summary>Whether a link belongs to <paramref name="module"/>: its definition key by <see cref="Owns"/>, or its slug address by the module
    /// slug.</summary>
    public static bool OwnsPath(string module, string? path)
        => KeyOfPath(path, out var isSlug) is { } key && (isSlug ? key == module : Owns(module, key));

    /// <summary>True when a link points at a definition of a switched-off module (/p/, /f/, /a/, /d/ followed by its key; query and fragment ignored). also a
    /// slug address of a module, <c>/m</c>, <c>/m/x</c>, <c>/m/x/new</c>, <c>/m/x/{id}</c>, <c>/m/x/&lt;screen&gt;</c>, <c>/m/&lt;screen&gt;</c>, and its API
    /// <c>/api/v1/m/x</c>. Slug addresses are lower case, so an old address such as <c>/Supply/Index</c> is not one.</summary>
    public bool IsDisabledPath(string? path)
    {
        if (_disabled.Length == 0 || string.IsNullOrWhiteSpace(path)) return false;
        return Opened(path) ?? _disabled.Any(m => OwnsPath(m, path));
    }

    /// <summary>True when the shared part of this key belongs to a switched-off module: a page of another module does not draw it.</summary>
    public bool IsDisabledPart(string key) => _opened.TryGetValue((Component, key.ToLowerInvariant()), out var off) && off;

    /// <summary>Whether the module of what a link opens is off: of the stored definition itself, else of the model or screen it is derived from; null when
    /// neither is known.</summary>
    private bool? Opened(string path)
    {
        if (KeyOfPath(path, out var isSlug)?.ToLowerInvariant() is not { } key) return null;
        var clean = path.Split('?', '#')[0];
        if (isSlug) key = string.Join('.', SlugsOf(clean)).ToLowerInvariant();
        else if (_opened.TryGetValue((RoutePrefixes.First(p => clean.Contains(p.Prefix, StringComparison.OrdinalIgnoreCase)).Kind, key), out var off))
            return off;
        for (; key.Contains('.'); key = key[..key.LastIndexOf('.')])   // m.x.s, then m.x
            foreach (var kind in SlugKindsOfLinks)
                if (_opened.TryGetValue((kind, key), out var derived)) return derived;
        return null;
    }

    /// <summary>The module slug of a slug address (<c>/m/...</c> or <c>/api/v1/m/...</c>), or null when the path is not one (a reserved prefix, an upper-case
    /// segment, no slug).</summary>
    public static string? ModuleOfAddress(string? path)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal)) return null;
        var first = SlugsOf(path).FirstOrDefault();
        return first is not null && Slug.IsValid(first) && !Slug.IsReserved(SlugKinds.Module, first) ? first : null;
    }

    /// <summary>The slugs of an address, without the root of the API before them.</summary>
    private static string[] SlugsOf(string path)
        => path.Split('/', StringSplitOptions.RemoveEmptyEntries) is var segments && segments is ["api", "v1", ..] ? segments[2..] : segments;
}

/// <summary>The runtime read side without the switched-off modules. A definition of such a module is "not found" (pages, forms, actions and data sources answer
/// 404) and is left out of every list, so the menu, starting rows, permissions, flows and models do not ship it.</summary>
public sealed class ModuleSwitchDefinitionStore(IDefinitionStore inner, ModuleSwitch modules) : IDefinitionStore
{
    public ModuleSwitch? Switch => modules;

    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        await modules.RefreshAsync(inner, ct);
        var found = await inner.GetPublishedAsync(kind, key, appKey, ct);
        return kind != ModuleSwitch.Kind && found is not null && modules.IsDisabled(found) ? null : found;
    }

    public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
    {
        await modules.RefreshAsync(inner, ct);
        var all = await inner.ListPublishedAsync(kind, appKey, ct);
        return modules.Any && kind != ModuleSwitch.Kind ? all.Where(d => !modules.IsDisabled(d)).ToList() : all;
    }
}
