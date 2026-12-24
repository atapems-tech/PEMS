using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1023, SCRUM-1030: the modules that are switched off in this installation. A module is a set of definitions whose keys start with the module key (ADR-0017), and its
/// switch is data of the module: the definition of kind <c>module</c> with the module key (<c>module/core/supply.json</c>, payload <c>{ "enabled": false }</c>), shipped by the
/// system seeder into the definition tables and changed by an administrator like any definition (a customized one is kept on upgrade). A switched-off module is hidden by its
/// key alone: nothing is deleted, and publishing <c>enabled: true</c> switches it on again. The list is read from the store at start (after the system seeder, <see cref="Changed"/>)
/// and then again at most every <see cref="Fresh"/>, so a published change shows without a restart. No setting in env.
/// </summary>
public sealed class ModuleSwitch
{
    /// <summary>The definition kind that carries the switch of a module.</summary>
    public const string Kind = "module";

    /// <summary>How long a read list of switched-off modules is used before it is read again.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(30);

    /// <summary>The link prefixes of the definition routes (page, form, action, data source).</summary>
    private static readonly string[] RoutePrefixes = ["/p/", "/f/", "/a/", "/d/"];

    /// <summary>What a setting name of <c>enabledFrom</c> starts with: a definition may ask a feature switch of the installation, never another setting.</summary>
    public const string SettingPrefix = "Features:";

    private readonly bool _fixed;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile string[] _disabled = [];
    private long _readAtTicks;   // UTC ticks of the last read; 0 = read at the next use

    /// <summary>The switch of the installation: read from the module definitions.</summary>
    public ModuleSwitch() { }

    /// <summary>Reads a setting of the installation by name, for a module that says <c>enabledFrom</c>. Without it only the definition decides.</summary>
    public Func<string, string?>? Setting { get; init; }

    /// <summary>A fixed list of switched-off module keys (commas, semicolons or spaces between them), never read from the store: for tests and tools.</summary>
    public ModuleSwitch(string? disabled)
    {
        _fixed = true;
        _disabled = Normalize((disabled ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>The keys in lower case, once each. SCRUM-1254: never the system module <c>admin</c>, which defines the system itself (and whose sidebar keys are <c>admin.*</c>).</summary>
    private static string[] Normalize(IEnumerable<string> keys) => keys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(m => m.Trim().ToLowerInvariant()).Where(m => m != Slug.AdminModule).Distinct().ToArray();

    /// <summary>The switched-off module keys, in lower case.</summary>
    public IReadOnlyList<string> Disabled => _disabled;

    public bool Any => _disabled.Length > 0;

    /// <summary>
    /// The keys of the module definitions that say <c>"enabled": false</c>; a definition without a readable <c>enabled</c> leaves its module on. SCRUM-1066: <c>enabledFrom</c> names the
    /// feature switch the installation used before the module became a definition (<c>"Features:X:Enabled"</c>): while that setting is exactly true the module is on, so an upgrade keeps it on.
    /// </summary>
    public static IReadOnlyList<string> DisabledOf(IEnumerable<PublishedDefinition> modules, Func<string, string?>? setting = null)
        => Normalize(modules.Where(d => JsonNode.Parse(d.PayloadJson) is JsonObject o && o["enabled"] is JsonValue v && v.TryGetValue<bool>(out var on) && !on && !SwitchedOn(o["enabledFrom"], setting)).Select(d => d.Key));

    /// <summary>Whether a value is the name of a feature switch.</summary>
    public static bool IsSettingName(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var name) && name.Length > SettingPrefix.Length && name.StartsWith(SettingPrefix, StringComparison.Ordinal);

    private static bool SwitchedOn(JsonNode? name, Func<string, string?>? setting) => setting is not null && IsSettingName(name) && bool.TryParse(setting(name!.GetValue<string>()), out var on) && on;

    /// <summary>Reads the module definitions again from <paramref name="store"/> when the list is older than <see cref="Fresh"/> (or after <see cref="Changed"/>). A fixed list is never read.</summary>
    public async Task RefreshAsync(IDefinitionStore store, CancellationToken ct = default)
    {
        if (_fixed || DateTime.UtcNow.Ticks - Interlocked.Read(ref _readAtTicks) < Fresh.Ticks) return;
        await _gate.WaitAsync(ct);
        try
        {
            if (DateTime.UtcNow.Ticks - Interlocked.Read(ref _readAtTicks) < Fresh.Ticks) return;
            _disabled = Normalize(DisabledOf(await store.ListPublishedAsync(Kind, "core", ct), Setting));
            Interlocked.Exchange(ref _readAtTicks, DateTime.UtcNow.Ticks);
        }
        finally { _gate.Release(); }
    }

    /// <summary>The module definitions changed (the system seeder shipped them, an administrator published one): the next use reads them again.</summary>
    public void Changed() => Interlocked.Exchange(ref _readAtTicks, 0);

    /// <summary>
    /// True when the key is a switched-off module key or starts with one followed by a hyphen ("supply" hides "supply-menu", not "supplyx"). SCRUM-1254: or by a dot, the slug
    /// address of the redesign (design §3.4d): "survey" hides the model "survey.question", the screens "survey.question.board" and "survey.home", and the workflow "survey.question".
    /// </summary>
    public bool IsDisabled(string? key)
    {
        var disabled = _disabled;
        if (disabled.Length == 0 || string.IsNullOrWhiteSpace(key)) return false;
        foreach (var m in disabled)
            if (Owns(m, key)) return true;
        return false;
    }

    /// <summary>
    /// SCRUM-1283: the module rule itself: the key belongs to <paramref name="module"/> (lower case) when it is the module key or starts with it and a hyphen or a dot, any case. <see cref="IsDisabled"/>
    /// asks it for every switched-off module; it holds for the system module <c>admin</c> too, which is never switched off.
    /// </summary>
    public static bool Owns(string module, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        var k = key.Trim().ToLowerInvariant();
        return k == module || k.StartsWith(module + "-", StringComparison.Ordinal) || k.StartsWith(module + ".", StringComparison.Ordinal);
    }

    /// <summary>
    /// SCRUM-1283: the module rule for a link: the key after <c>/p/ /f/ /a/ /d/</c> (query and fragment ignored), else the module slug of a slug address (<see cref="ModuleOfAddress"/>).
    /// <see cref="IsDisabledPath"/> asks it; null when the path names no module.
    /// </summary>
    public static string? KeyOfPath(string? path, out bool isSlug)
    {
        isSlug = false;
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim();
        var cut = p.IndexOfAny(new[] { '?', '#' });
        if (cut >= 0) p = p[..cut];
        foreach (var prefix in RoutePrefixes)
        {
            var at = p.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            return Uri.UnescapeDataString(p[(at + prefix.Length)..].Split('/', 2)[0]);
        }
        isSlug = true;
        return ModuleOfAddress(p);
    }

    /// <summary>SCRUM-1283: whether a link belongs to <paramref name="module"/>: its definition key by <see cref="Owns"/>, or its slug address by the module slug.</summary>
    public static bool OwnsPath(string module, string? path)
        => KeyOfPath(path, out var isSlug) is { } key && (isSlug ? key == module : Owns(module, key));

    /// <summary>
    /// True when a link points at a definition of a switched-off module (/p/, /f/, /a/, /d/ followed by its key; query and fragment ignored). SCRUM-1254 (SCRUM-1258): also a slug address
    /// of a module, <c>/m</c>, <c>/m/x</c>, <c>/m/x/new</c>, <c>/m/x/{id}</c>, <c>/m/x/&lt;screen&gt;</c>, <c>/m/&lt;screen&gt;</c>, and its API <c>/api/m/x</c>: the first segment (after <c>/api</c>) is
    /// the module slug. Slug addresses are lower case, so an old address such as <c>/Supply/Index</c> is not one.
    /// </summary>
    public bool IsDisabledPath(string? path)
    {
        if (_disabled.Length == 0 || string.IsNullOrWhiteSpace(path)) return false;
        return _disabled.Any(m => OwnsPath(m, path));
    }

    /// <summary>SCRUM-1254: the module slug of a slug address (<c>/m/...</c> or <c>/api/m/...</c>), or null when the path is not one (a reserved prefix, an upper-case segment, no slug).</summary>
    public static string? ModuleOfAddress(string? path)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal)) return null;
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;
        var first = segments[0] == "api" ? (segments.Length > 1 ? segments[1] : null) : segments[0];
        return first is not null && Slug.IsValid(first) && !Slug.IsReserved(SlugKinds.Module, first) ? first : null;
    }
}

/// <summary>
/// SCRUM-1023: the runtime read side without the switched-off modules. A definition of such a module is "not found" (pages, forms, actions and data
/// sources answer 404) and is left out of every list, so the menu, reference-data, permission-set, workflow and record-type appliers
/// do not ship it. SCRUM-1030: the switch is read from the module definitions of <paramref name="inner"/> first; a module definition itself is never hidden.
/// </summary>
public sealed class ModuleSwitchDefinitionStore(IDefinitionStore inner, ModuleSwitch modules) : IDefinitionStore
{
    public async Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
    {
        await modules.RefreshAsync(inner, ct);
        return kind != ModuleSwitch.Kind && modules.IsDisabled(key) ? null : await inner.GetPublishedAsync(kind, key, appKey, ct);
    }

    public async Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
    {
        await modules.RefreshAsync(inner, ct);
        var all = await inner.ListPublishedAsync(kind, appKey, ct);
        return modules.Any && kind != ModuleSwitch.Kind ? all.Where(d => !modules.IsDisabled(d.Key)).ToList() : all;
    }
}
