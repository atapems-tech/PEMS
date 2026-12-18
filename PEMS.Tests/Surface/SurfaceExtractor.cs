using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Workflow;
using PEMS.UI.Abstractions;
using PEMS.UI.Components;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>
/// SCRUM-1283 (E1 step 0, "nothing lost" as a test): the resolved surface of one group of shipped definitions, read through the product's own resolution path (<see cref="SurfaceWorld"/>), never
/// through a copy of its rules. A group is a shipped module (the module rule of <see cref="ModuleSwitch.Owns"/>), or, for a definition no module owns, <c>platform/&lt;first key segment&gt;</c>
/// (<see cref="GroupOf"/>): every shipped definition is in exactly one group. Generic: nothing here knows a module. The surface is a JSON object with sorted keys and no hashes, timestamps or ids:
/// <list type="bullet">
/// <item><c>definitions</c>: the shipped definitions of the group by kind (the coverage list);</item>
/// <item><c>addresses</c>: every address a user can reach, keyed by the address (<c>/p/k</c>, <c>/f/k</c>, <c>/f/k/{id}</c>, <c>/a/k</c>, <c>/d/k</c>, the slug addresses <c>/m/x...</c>,
/// <c>GET /api/m/x...</c>, <c>redirect /Old/Path</c>), with its kind, key, permission, handler or provider, and for pages the parts and their whole grid columns, for forms the whole field
/// descriptors (every public property of <see cref="FieldDescriptor"/>, the columns of repeating rows included);</item>
/// <item><c>workflows</c>: statuses and transitions with roles; <c>menus</c>: the sidebar items with their rules;</item>
/// <item><c>roles</c>: per role the system knows (<see cref="KnownRolesAsync"/>) that reaches anything of the group: the addresses it may open or run (<c>may</c>, the executors' and the
/// handlers' and providers' own access decisions), the parts and row actions the page renderer shows it (<c>shows</c>), the sidebar items it sees (<c>menu</c>) and the workflow steps it may
/// take (<c>steps</c>).</item>
/// <item><c>facts</c> (SCRUM-1303): the record and flow facts of the group in one form for both kinds, keyed by the legacy key (<see cref="SurfaceFacts"/>).</item>
/// </list>
/// The candidate addresses are the group's own definitions, the addresses the model store derives for its models (<see cref="DerivedModelStore.DerivedKeys"/>) and the slug addresses of its
/// models and screens (<see cref="ModelAddresses.OfModel"/>, <see cref="ModelAddresses.OfScreen"/>), the API routes of <see cref="ModelApiController"/> (<see cref="ModelApiController.Runners"/>),
/// the rows of the route table (<see cref="RouteTable.RowsAsync"/>), and every address of the group that a resolved page, form or action names (followed until no new one is found). A derived
/// candidate that resolves to nothing is left out; a named one that resolves to nothing is kept with <c>found: false</c> (a broken link).
/// </summary>
internal sealed class SurfaceExtractor(SurfaceWorld world)
{
    public const string Nothing = "(nothing)";
    public const string PlatformPrefix = "platform/";

    private static readonly Regex HostLink = new(@"(?<![A-Za-z0-9_])/(?<kind>[afpd])/(?<key>[a-z0-9][a-z0-9._-]*)(?<rest>/\{|/\{\{|/[0-9])?", RegexOptions.Compiled);
    private static readonly Regex Placeholder = new(@"\{\{[^}]*\}\}|\{[^}]*\}", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Described = new(PemsJson.Options) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static readonly Lazy<IReadOnlyList<string>> ModuleKeys = new(SurfaceWorld.ShippedModules);

    // the engine pieces, built once per extractor (each call would build its handler and provider maps again)
    private readonly DefinitionPipeline _open = world.Pipeline(open: true);
    private readonly DefinitionPipeline _pipeline = world.Pipeline();
    private readonly PageRenderer _openRenderer = world.Renderer(open: true);
    private readonly PageRenderer _renderer = world.Renderer();
    private readonly ActionExecutor _actions = world.Actions();
    private readonly DataSourceExecutor _data = world.Data();
    private readonly FormOptionsHydrator _options = world.OptionsHydrator();
    private IReadOnlyList<string>? _known;
    // what does not change between groups, read once (the world is fixed once built)
    private readonly Dictionary<string, IReadOnlyList<PublishedDefinition>> _lists = new(StringComparer.Ordinal);
    private IReadOnlyList<PEMS.Application.DTOs.NavigationMenuItemDto>? _menuItems;
    private readonly Dictionary<string, IReadOnlyList<string>> _visibleMenu = new(StringComparer.Ordinal);
    private IReadOnlyList<(string Group, string Address, JsonObject Redirect)>? _redirects;
    // SCRUM-1283 (time): an answer that depends only on the product's access is reused for a role that gets the same answers to the same questions (SurfaceWorld.Tracing)
    private readonly Dictionary<string, List<(List<SurfaceWorld.Asked> Asked, object Result)>> _memo = new(StringComparer.Ordinal);

    private async Task<IReadOnlyList<PublishedDefinition>> ListAsync(string kind, CancellationToken ct)
    {
        if (!_lists.TryGetValue(kind, out var list)) _lists[kind] = list = await world.Store.ListPublishedAsync(kind, SurfaceWorld.AppKey, ct);
        return list;
    }

    /// <summary>
    /// The answer of <paramref name="run"/> for these roles: run once per set of access answers. The run is traced; another role that gets the same answers to every question the run asked
    /// gets the same result, so only runs that depend on nothing but the product's access may come here.
    /// </summary>
    private async Task<T> ByAnswersAsync<T>(string memoKey, IReadOnlyCollection<string> roles, Func<Task<T>> run) where T : notnull
    {
        if (_memo.TryGetValue(memoKey, out var entries))
            foreach (var (asked, result) in entries)
                if (await world.SameAnswersAsync(asked, roles)) return (T)result;
        var trace = new List<SurfaceWorld.Asked>();
        T value;
        using (SurfaceWorld.Tracing(trace)) value = await run();
        if (entries is null) _memo[memoKey] = entries = [];
        entries.Add((trace, value));
        return value;
    }

    // ------------------------------------------------------------------ groups

    /// <summary>The group of a definition key: the shipped module that owns it (<see cref="ModuleSwitch.Owns"/>; the longest when two would), else <c>platform/</c> and its first key segment.</summary>
    public static string GroupOf(string key)
        => ModuleKeys.Value.Where(m => ModuleSwitch.Owns(m, key)).MaxBy(m => m.Length)
           ?? PlatformPrefix + Regex.Split(key.Trim().ToLowerInvariant(), "[-._]")[0];

    /// <summary>The group of a link: the group of the key it names, or the module of its slug address (<see cref="ModuleSwitch.KeyOfPath"/>); null when it names neither.</summary>
    public static string? GroupOfPath(string? path)
    {
        if (ModuleSwitch.KeyOfPath(path, out var isSlug) is not { } key) return null;
        if (!isSlug) return GroupOf(key);
        return ModuleKeys.Value.Contains(key) ? key : PlatformPrefix + key;
    }

    /// <summary>Every group of the shipped package: the modules, then the platform groups of the definitions no module owns.</summary>
    public static IReadOnlyList<string> Groups()
        => ModuleKeys.Value.Concat(SurfaceWorld.ShippedDefinitions().Select(d => GroupOf(d.Key))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

    /// <summary>The API routes of <see cref="ModelApiController"/>, read from its attributes; what each runs is the controller's own <see cref="ModelApiController.Runners"/>.</summary>
    public static IReadOnlyList<(string Method, string Verb, string Template)> ApiRoutes()
    {
        var type = typeof(ModelApiController);
        var root = type.GetCustomAttribute<RouteAttribute>()!.Template;
        var list = new List<(string, string, string)>();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            foreach (var verb in method.GetCustomAttributes<HttpMethodAttribute>())
                list.Add((method.Name, verb.HttpMethods.Single(), (root + "/" + verb.Template).TrimEnd('/')));
        return list;
    }

    /// <summary>The route template with the module and model filled (a template's own parameters, not a rule of the product).</summary>
    private static string ApiAddress(string verb, string template, string module, string model)
        => verb + " /" + Regex.Replace(template, @"\{(\w+)(:[^}]*)?\}", m => m.Groups[1].Value switch { "module" => module, "model" => model, var name => "{" + name + "}" });

    private static string HostOf(string kind, string key) => kind switch { "page" => "/p/", "form" => "/f/", "action" => "/a/", _ => "/d/" } + key;

    // ------------------------------------------------------------------ the surface

    public async Task<JsonObject> ExtractAsync(string group, CancellationToken ct = default)
    {
        bool Mine(string? key) => !string.IsNullOrWhiteSpace(key) && GroupOf(key) == group;
        var addresses = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
        var named = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var slugHosts = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string address, bool isNamed)
        {
            if (isNamed) named.Add(address);
            if (seen.Add(address)) queue.Enqueue(address);
        }

        async Task<IReadOnlyList<PublishedDefinition>> MembersAsync(string kind) => (await ListAsync(kind, ct)).Where(d => Mine(d.Key)).ToList();

        // the group's own definitions
        foreach (var d in await MembersAsync("page")) Add("/p/" + d.Key, true);
        foreach (var d in await MembersAsync("form")) { Add("/f/" + d.Key, true); Add("/f/" + d.Key + "/" + ModelAddresses.IdSlot, false); }
        foreach (var d in await MembersAsync("action")) Add("/a/" + d.Key, true);
        foreach (var d in await MembersAsync("data-source")) Add("/d/" + d.Key, true);

        // the models and screens: what the model store derives, their slug addresses and the API of each model
        var api = new List<(string Address, string Runs)>();
        foreach (var key in (await MembersAsync(SlugKinds.Model)).Select(d => d.Key).Order(StringComparer.Ordinal))
        {
            if (!RecordSql.IsModelKey(key, out var m, out var x)) continue;
            foreach (var (kind, derived) in DerivedModelStore.DerivedKeys(key))
            {
                Add(HostOf(kind, derived), false);
                if (kind == "form") Add(HostOf(kind, derived) + "/" + ModelAddresses.IdSlot, false);
            }
            foreach (var (slug, host) in ModelAddresses.OfModel(m, x)) { slugHosts[slug] = host; Add(slug, false); }
            foreach (var (method, verb, template) in ApiRoutes())
                api.Add((ApiAddress(verb, template, m, x), ModelApiController.Runners.ContainsKey(method) ? ModelApiController.Runs(method, key) : "?" + method));
        }
        foreach (var screen in (await MembersAsync(SlugKinds.Screen)).OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var (slug, host) = ModelAddresses.OfScreen(screen.Key, ModelAddresses.IsForm(screen.PayloadJson));
            slugHosts[slug] = host;
            Add(slug, false);
            Add(host, false);
            if (host.StartsWith("/f/", StringComparison.Ordinal)) Add(host + "/" + ModelAddresses.IdSlot, false);
        }

        // follow what the resolved definitions name
        while (queue.Count > 0)
        {
            var address = queue.Dequeue();
            var entry = await ResolveAsync(address, slugHosts, ct);
            if (entry is null) continue;
            addresses[address] = entry;
            foreach (var next in Named(entry, group)) Add(next, true);
        }
        foreach (var address in named.Where(a => !addresses.ContainsKey(a)))
            addresses[address] = new JsonObject { ["kind"] = KindOf(address), ["found"] = false };
        // the API of each model runs a data source or an action: found when that one is
        foreach (var (address, runs) in api)
            if (addresses.TryGetValue(runs, out var target) && target["found"] is null) addresses[address] = new JsonObject { ["kind"] = "api", ["runs"] = runs };
        // the rows of the route table that belong to the group
        foreach (var (address, redirect) in await RedirectsAsync(group, ct)) addresses[Unique(addresses, address)] = redirect;

        var surface = new JsonObject
        {
            ["group"] = group,
            ["shippedOff"] = world.ShippedOff.Contains(group) ? true : null,
            ["definitions"] = Definitions(group),
            ["addresses"] = Obj(addresses.Select(p => (p.Key, (JsonNode?)p.Value))),
            ["workflows"] = await WorkflowsAsync(Mine, ct),
            ["menus"] = await MenusAsync(group),
            // what the product's appliers reported about the group's definitions when the world was built (a grant to a role that does not exist, say): a fix shows as a change
            ["appliers"] = Obj(world.Problems.Where(p => ProblemKey(p) is { } k && Mine(k)).Distinct().Order(StringComparer.Ordinal).Select(p => (p, (JsonNode?)true))),
        };
        surface["roles"] = await RolesAsync(addresses, (JsonObject)surface["menus"]!, await ModelFlowsAsync(Mine, ct), ct);
        // SCRUM-1303 (C1): the conversion parity facts, keyed by the legacy key, so an old module and its converted module land on the same pointers
        surface["facts"] = await SurfaceFacts.ExtractAsync(world, Mine, ct);
        return (JsonObject)Canonical(surface)!;
    }

    /// <summary>The first definition key a problem of an applier names (<c>... key: ...</c>), so each problem is in one group.</summary>
    private static string? ProblemKey(string problem)
        => Regex.Matches(problem, @"[a-z][a-z0-9._-]+").Select(m => m.Value).FirstOrDefault(k => problem.Contains(" " + k + ":", StringComparison.Ordinal) || problem.StartsWith(k + ":", StringComparison.Ordinal));

    private static JsonObject Definitions(string group)
        => Obj(SurfaceWorld.ShippedDefinitions().Where(d => GroupOf(d.Key) == group).GroupBy(d => d.Kind).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, (JsonNode?)Sorted(g.Select(d => d.Key)))));

    private static string KindOf(string address) => address switch
    {
        _ when address.StartsWith("/p/", StringComparison.Ordinal) => "page",
        _ when address.StartsWith("/f/", StringComparison.Ordinal) => "form",
        _ when address.StartsWith("/a/", StringComparison.Ordinal) => "action",
        _ when address.StartsWith("/d/", StringComparison.Ordinal) => "data-source",
        _ => "slug",
    };

    private async Task<JsonObject?> ResolveAsync(string address, IReadOnlyDictionary<string, string> slugHosts, CancellationToken ct)
    {
        var key = address.Length > 3 ? address[3..].Split('/', 2)[0] : "";
        return KindOf(address) switch
        {
            "page" => await PageAsync(key, ct),
            "form" => await FormAsync(key, address.EndsWith("/" + ModelAddresses.IdSlot, StringComparison.Ordinal) ? FormModes.Edit : FormModes.Create, ct),
            "action" => await ActionAsync(key, ct),
            "data-source" => await DataSourceAsync(key, ct),
            _ => await SlugAsync(address, slugHosts, ct),
        };
    }

    // ------------------------------------------------------------------ pages

    private sealed class Observer : IPagePartObserver
    {
        public List<(string Id, string Component, JsonObject Instance, JsonObject Options, string? HiddenBy)> Parts { get; } = [];
        public void Part(string id, string component, JsonObject instance, JsonObject options, string? hiddenBy) => Parts.Add((id, component, instance, options, hiddenBy));
    }

    private static PipelineRequest Request(string kind, string key, IReadOnlyCollection<string> roles, IReadOnlyDictionary<string, string>? parameters = null)
        => new(kind, key, SurfaceWorld.AppKey, SurfaceWorld.Culture, roles, SurfaceWorld.Probe, parameters);

    private async Task<JsonObject?> PageAsync(string key, CancellationToken ct)
    {
        var result = await _open.RunAsync(Request("page", key, []), ct);
        if (!result.Ok) return null;
        var payload = (JsonObject)result.Resolved!.Payload;
        var entry = new JsonObject
        {
            ["kind"] = "page", ["key"] = key, ["title"] = Text(result.Resolved.Source.TitleJson),
            ["permission"] = Str(payload["permission"]), ["layout"] = Str(payload["layout"]), ["template"] = Str(payload["template"]), ["route"] = Str(payload["route"]),
            ["public"] = payload["public"] is JsonValue pub && pub.GetValueKind() == JsonValueKind.True ? true : null,
        };
        var observer = new Observer();
        var rendered = await _openRenderer.RenderAsync(result.Resolved, Request("page", key, []), CultureInfo.GetCultureInfo(SurfaceWorld.Culture), observer, ct);
        var parts = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var (id, component, instance, _, _) in observer.Parts) parts[Unique(parts, id)] = Part(component, instance);
        entry["parts"] = Obj(parts);
        entry["partOrder"] = new JsonArray(observer.Parts.Select(p => (JsonNode?)p.Id).Distinct().ToArray());
        if (rendered.Problems.Count > 0) entry["problems"] = Obj(rendered.Problems.Distinct().Order(StringComparer.Ordinal).Select(p => (p, (JsonNode?)true)));
        return entry;
    }

    private static string Unique<T>(IDictionary<string, T> map, string id)
    {
        var name = id;
        for (var n = 2; map.ContainsKey(name); n++) name = id + "#" + n.ToString(CultureInfo.InvariantCulture);
        return name;
    }

    /// <summary>
    /// The whole of an item as the product reads it: deserialised into <typeparamref name="T"/> with the product's JSON options and written back (every public property, defaults included, nulls
    /// left out, keys sorted by <see cref="Canonical"/>). An item the type does not read is kept as it is written, so nothing is dropped.
    /// </summary>
    internal static JsonNode? Whole<T>(JsonObject item)
    {
        try { return item.Deserialize<T>(PemsJson.Options) is { } typed ? JsonSerializer.SerializeToNode(typed, Described) : item.DeepClone(); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException) { return item.DeepClone(); }
    }

    /// <summary>One part: its component, the permission and visible expression it names, its whole grid columns (<see cref="GridColumn"/>) or record fields, and the addresses it links to.</summary>
    private static JsonObject Part(string component, JsonObject instance)
    {
        var options = ComponentSettings.Options(instance);
        var part = new JsonObject
        {
            ["component"] = component, ["permission"] = Str(instance["permission"]), ["visible"] = Str(instance["visible"]),
            ["label"] = TextOf(options["label"] ?? options["text"] ?? options["title"]),
        };
        foreach (var list in new[] { "columns", "fields" })
        {
            if (options[list] is not JsonArray items) continue;
            var map = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
            var order = new JsonArray();
            foreach (var item in items.OfType<JsonObject>())
            {
                var name = Unique(map, Str(item["key"]) ?? Str(item["name"]) ?? Str(item["field"]) ?? "?");
                order.Add(name);
                map[name] = list == "columns" ? Whole<GridColumn>(item) : item.DeepClone();
            }
            part[list] = Obj(map);
            part[list == "columns" ? "columnOrder" : "fieldOrder"] = order;
        }
        var links = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        Links(options, "", links);
        if (links.Count > 0) part["links"] = Obj(links);
        return part;
    }

    private static string RowActionName(JsonObject action, int index) => Str(action["key"]) ?? Str(action["url"]) ?? Str(action["href"]) ?? index.ToString(CultureInfo.InvariantCulture);

    /// <summary>Every address a part's options name (a string that starts with one slash), by its path in the options; columns and fields are read above.</summary>
    private static void Links(JsonNode? node, string path, IDictionary<string, JsonNode?> into)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (name, value) in o)
                    if (path.Length > 0 || name is not ("columns" or "fields")) Links(value, path.Length == 0 ? name : path + "." + name, into);
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                    Links(a[i], path + "[" + (a[i] is JsonObject item ? Str(item["key"]) ?? Str(item["id"]) ?? Str(item["name"]) ?? i.ToString(CultureInfo.InvariantCulture) : i.ToString(CultureInfo.InvariantCulture)) + "]", into);
                break;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String && (string?)v is { Length: > 1 } s && s[0] == '/' && s[1] != '/':
                into[path] = s;
                break;
        }
    }

    // ------------------------------------------------------------------ forms, actions, data sources, slug addresses

    private async Task<JsonObject?> FormAsync(string key, string mode, CancellationToken ct)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal) { [FormModes.Parameter] = mode };
        if (mode == FormModes.Edit) parameters["id"] = "1";
        var result = await _open.RunAsync(Request("form", key, [], parameters), ct);
        if (!result.Ok) return null;
        var payload = (JsonObject)result.Resolved!.Payload;
        var fields = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        var order = new JsonArray();
        foreach (var f in (payload["fields"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var name = Unique(fields, Str(f["name"]) ?? "?");
            order.Add(name);
            fields[name] = Whole<FieldDescriptor>(f);
        }
        return new JsonObject
        {
            ["kind"] = "form", ["key"] = result.Resolved.Source.Key, ["mode"] = mode, ["title"] = TextOf(payload["title"]) ?? Text(result.Resolved.Source.TitleJson),
            ["permission"] = Str(payload["permission"]), ["submits"] = Str(payload["actionKey"]) is { } submits ? "/a/" + submits : null,
            ["fields"] = Obj(fields), ["fieldOrder"] = order,
        };
    }

    private async Task<JsonObject?> ActionAsync(string key, CancellationToken ct)
    {
        var root = await _actions.ResolveAsync(key, SurfaceWorld.AppKey, ct);
        if (root is null) return null;
        var handler = Str(root["handler"]);
        world.Handlers.TryGetValue(handler ?? "", out var h);
        return new JsonObject
        {
            ["kind"] = "action", ["key"] = key, ["handler"] = handler, ["handlerRoles"] = h?.AllowedRoles is { } allowed ? Sorted(allowed) : null,
            ["handlerKnown"] = h is null ? false : null, ["handlerGate"] = h is IAccessGate<ActionInvocation> ? true : null,
            ["permission"] = Str(root["permission"]), ["stepUp"] = root["stepUp"] is null ? null : true, ["redirect"] = Str(root["redirect"]),
            ["success"] = TextOf(root["success"]), ["parameters"] = root["parameters"]?.DeepClone(),
        };
    }

    private async Task<JsonObject?> DataSourceAsync(string key, CancellationToken ct)
    {
        var published = await world.Store.GetPublishedAsync("data-source", key, SurfaceWorld.AppKey, ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root) return null;
        var provider = Str(root["provider"]);
        object? p = world.GridProviders.FirstOrDefault(g => g.Key == provider) ?? (object?)world.OptionsProviders.FirstOrDefault(o => o.Key == provider);
        var roles = (p as IGridDataProvider)?.AllowedRoles ?? (p as IDataSourceProvider)?.AllowedRoles;
        return new JsonObject
        {
            ["kind"] = "data-source", ["key"] = key, ["serves"] = Str(root["kind"]), ["provider"] = provider, ["providerKnown"] = provider is not null && p is null ? false : null,
            ["providerGate"] = p is IAccessGate<GridDataRequest> or IAccessGate<DataSourceRequest> ? true : null,
            ["providerRoles"] = roles is null ? null : Sorted(roles), ["permission"] = Str(root["permission"]), ["parameters"] = root["parameters"]?.DeepClone(), ["items"] = root["items"]?.DeepClone(),
        };
    }

    /// <summary>
    /// A slug address: the host address the product maps it to. A model's or screen's own slug address carries its host from <see cref="ModelAddresses.OfModel"/> or
    /// <see cref="ModelAddresses.OfScreen"/> (the table the middleware's rewrite reads), and the rewrite of its sample (the id 1) must agree; another slug link keeps the rewrite as it is.
    /// </summary>
    private async Task<JsonObject?> SlugAsync(string address, IReadOnlyDictionary<string, string> slugHosts, CancellationToken ct)
    {
        var sample = address.Replace(ModelAddresses.IdSlot, "1", StringComparison.Ordinal);
        if (ModelAddresses.Segments(sample) is not { } segments) return null;
        var rewritten = await ModelAddresses.RewriteAsync(segments,
            async k => await world.Store.GetPublishedAsync(SlugKinds.Model, k, SurfaceWorld.AppKey, ct) is not null,
            async k => await world.Store.GetPublishedAsync(SlugKinds.Screen, k, SurfaceWorld.AppKey, ct) is { } s ? (true, ModelAddresses.IsForm(s.PayloadJson)) : (false, false));
        if (rewritten is null) return null;
        if (!slugHosts.TryGetValue(address, out var host)) return new JsonObject { ["kind"] = "slug", ["target"] = rewritten };
        var agrees = host.Replace(ModelAddresses.IdSlot, "1", StringComparison.Ordinal) == rewritten;
        return new JsonObject { ["kind"] = "slug", ["target"] = host, ["rewrite"] = agrees ? null : rewritten };
    }

    /// <summary>The address a slug or API address leads to in the address list (<c>/p/k?id={id}</c> is the page <c>/p/k</c>; <c>/f/k/{id}</c> is the edit form).</summary>
    private static string? Host(JsonObject entry) => (Str(entry["target"]) ?? Str(entry["runs"]))?.Split('?', 2)[0];

    /// <summary>The addresses of the group that a resolved page, form or action names: <c>/a/ /f/ /p/ /d/</c> links, slug addresses, <c>actionKey</c>, <c>optionsFrom</c> and <c>dataSource</c>.</summary>
    private static IEnumerable<string> Named(JsonObject entry, string group)
    {
        bool Mine(string key) => GroupOf(key) == group;
        var found = new SortedSet<string>(StringComparer.Ordinal);
        if (Host(entry) is { } host && GroupOfPath(host) == group) found.Add(host);
        void Walk(JsonNode? node, string? property)
        {
            switch (node)
            {
                case JsonObject o: foreach (var (name, value) in o) Walk(value, name); break;
                case JsonArray a: foreach (var item in a) Walk(item, property); break;
                case JsonValue v when v.GetValueKind() == JsonValueKind.String && (string?)v is { Length: > 0 } s:
                    if (property is "actionKey" && Mine(s)) found.Add("/a/" + s);
                    if (property is "optionsFrom" or "dataSource" or "searchSource" or "dependsSource" or "source" && Mine(s) && !s.Contains('/')) found.Add("/d/" + s);
                    if (s.StartsWith("from:", StringComparison.Ordinal) && Mine(s[5..])) found.Add("/d/" + s[5..]);
                    foreach (Match m in HostLink.Matches(s))
                    {
                        var key = m.Groups["key"].Value.TrimEnd('.', '-');
                        if (!Mine(key)) continue;
                        var kind = m.Groups["kind"].Value;
                        found.Add("/" + kind + "/" + key + (kind == "f" && m.Groups["rest"].Success ? "/" + ModelAddresses.IdSlot : ""));
                    }
                    if (s[0] == '/' && !s.StartsWith("/api/", StringComparison.Ordinal))
                    {
                        var path = Placeholder.Replace(s.Split('?', '#')[0], "1");
                        if (ModelAddresses.Segments(path) is { } segments && GroupOfPath(path) == group)
                            found.Add("/" + string.Join('/', segments.Select(g => g.All(char.IsDigit) ? ModelAddresses.IdSlot : g)));
                    }
                    break;
            }
        }
        Walk(entry, null);
        return found;
    }

    // ------------------------------------------------------------------ redirects, workflows, menus

    /// <summary>
    /// The rows of the route table (<see cref="RouteTable.RowsAsync"/>, in the order it tries them) that belong to the group: the group of where the table sends the row's own sample request,
    /// else of its declared target, else of the definition the row came from; so each row is in exactly one group.
    /// </summary>
    private async Task<IReadOnlyList<(string Address, JsonObject Redirect)>> RedirectsAsync(string group, CancellationToken ct)
    {
        if (_redirects is null)
        {
            var table = world.Routes();
            var all = new List<(string, string, JsonObject)>();
            foreach (var row in await table.RowsAsync(SurfaceWorld.AppKey, ct))
            {
                var match = await table.MatchAsync(row.SamplePath, row.SampleQuery, SurfaceWorld.AppKey, ct);
                var (address, redirect) = Redirect(row, match);
                all.Add((GroupOfPath(match?.Location) ?? GroupOfPath(row.Target) ?? GroupOf(row.Key), address, redirect));
            }
            _redirects = all;
        }
        return _redirects.Where(r => r.Group == group).Select(r => (r.Address, (JsonObject)r.Redirect.DeepClone())).ToList();
    }

    private static (string Address, JsonObject Redirect) Redirect(RouteTable.Row row, RouteMatch? match)
    {
        {
            var address = "redirect /" + row.Pattern + (row.FromQuery.Count == 0 ? "" : "?" + string.Join('&', row.FromQuery.Select(n => n + "={" + n + "}")));
            return (address, new JsonObject
            {
                ["kind"] = "redirect", ["definition"] = row.Key, ["declared"] = row.Target, ["sample"] = row.SamplePath + row.SampleQuery, ["goesTo"] = match?.Location,
                ["permanent"] = match?.Permanent == true ? true : null,
            });
        }
    }

    private async Task<IReadOnlyList<(string Key, ModelFlow Flow)>> ModelFlowsAsync(Func<string?, bool> mine, CancellationToken ct)
        => (await ListAsync(SlugKinds.Workflow, ct))
            .Where(d => mine(d.Key) && WorkflowDefinitionApplier.IsModelWorkflow(d.PayloadJson))
            .Select(d => (d.Key, Flow: ModelFlow.Parse(d.Key, d.PayloadJson))).Where(f => f.Flow is not null).Select(f => (f.Key, f.Flow!)).ToList();

    private async Task<JsonObject> WorkflowsAsync(Func<string?, bool> mine, CancellationToken ct)
    {
        var result = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var d in (await ListAsync(SlugKinds.Workflow, ct)).Where(d => mine(d.Key)))
        {
            if (WorkflowDefinitionApplier.IsModelWorkflow(d.PayloadJson))
            {
                if (ModelFlow.Parse(d.Key, d.PayloadJson) is not { } flow) { result[d.Key] = new JsonObject { ["kind"] = "model", ["parses"] = false }; continue; }
                RecordSql.IsModelKey(flow.ModelKey, out var m, out var x);
                result[d.Key] = new JsonObject
                {
                    ["kind"] = "model", ["model"] = flow.ModelKey,
                    ["statuses"] = Obj(flow.Statuses.Select(s => (s.Slug, (JsonNode?)new JsonObject
                    {
                        ["title"] = Pair(s.En, s.Fa), ["initial"] = s.Initial ? true : null, ["final"] = s.Final ? true : null, ["retired"] = s.Retired ? true : null,
                    }))),
                    ["transitions"] = Obj(flow.Transitions.Select(t => (t.Slug, (JsonNode?)new JsonObject
                    {
                        ["title"] = Pair(t.En, t.Fa), ["from"] = Sorted(t.From), ["to"] = t.To, ["roles"] = Sorted(t.Roles), ["permission"] = ModelRecords.Permission(m, x, t.Slug),
                        ["condition"] = t.Condition, ["effects"] = new JsonArray(t.Effects.Select(e => (JsonNode?)(e.Kind + ":" + (e.Field ?? e.Model ?? e.Function ?? string.Join('|', e.Roles)))).ToArray()),
                        ["retired"] = t.Retired ? true : null,
                    }))),
                };
                continue;
            }
            var (shipped, problems) = ShippedWorkflow.Parse(d.PayloadJson);
            if (shipped is null) { result[d.Key] = new JsonObject { ["kind"] = "platform", ["problems"] = new JsonArray(problems.Select(p => (JsonNode?)p).ToArray()) }; continue; }
            result[d.Key] = new JsonObject
            {
                ["kind"] = "platform", ["module"] = shipped.Module, ["context"] = shipped.Context, ["name"] = shipped.Name,
                ["statuses"] = Obj(shipped.Stages.Select(s => (s.Key, (JsonNode?)new JsonObject
                {
                    ["title"] = Pair(s.Name, s.NameFa), ["order"] = s.Order, ["type"] = s.StageType, ["role"] = s.ResponsibleRole, ["responsible"] = s.Responsible?.Key ?? s.ResponsibilityKey,
                    ["approval"] = s.ApprovalStrategy, ["escalationRole"] = s.EscalationRole, ["timeoutHours"] = s.TimeoutHours, ["status"] = s.BusinessStatus, ["entry"] = s.EntryCondition,
                }))),
                ["transitions"] = Obj(shipped.Transitions.Select(t => ((t.From ?? "(start)") + " > " + (t.To ?? "(end)") + " : " + t.Action, (JsonNode?)new JsonObject
                {
                    ["title"] = Pair(t.Label, t.LabelFa), ["permission"] = t.Permission, ["condition"] = t.Condition, ["forbidInitiator"] = t.ForbidInitiator ? true : null,
                }))),
            };
        }
        return Obj(result);
    }

    private static string? MenuUrl(PEMS.Application.DTOs.NavigationMenuItemDto item)
        => item.ExternalPath ?? (item.Controller is null ? null : "/" + string.Join('/', new[] { item.Area, item.Controller, item.Action }.Where(s => !string.IsNullOrEmpty(s))));

    private async Task<JsonObject> MenusAsync(string group)
    {
        var menu = world.Services.GetRequiredService<PEMS.Application.Interfaces.INavigationMenuService>();
        var result = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var item in _menuItems ??= await menu.GetAllForAdminAsync())
        {
            var url = MenuUrl(item);
            if ((GroupOfPath(url) ?? GroupOf(item.Key)) != group) continue;   // one group per item: where it leads, else its key
            result[item.Key] = new JsonObject
            {
                ["kind"] = item.Kind, ["parent"] = item.ParentKey, ["order"] = item.SortOrder, ["title"] = Pair(item.TitleEn, item.TitleFa), ["titleKey"] = item.TitleKey,
                ["rule"] = item.VisibilityRule, ["url"] = url, ["active"] = item.IsActive ? null : false,
            };
        }
        return Obj(result);
    }

    // ------------------------------------------------------------------ the access matrix

    /// <summary>
    /// Every role the system knows once it has started (compared without case; the first spelling found is kept): the identity roles (the system roles, the roles the seeders, the role
    /// catalogue and the appliers created), the roles the permission sets name, the roles of the legacy grant tables, the roles of the workflow transitions and stages, the roles the action
    /// handlers and data providers allow, the read and write roles of the record types and entities, <c>SystemAdmin</c>, and a user with no role (<see cref="Nothing"/>).
    /// </summary>
    public async Task<IReadOnlyList<string>> KnownRolesAsync(CancellationToken ct = default)
    {
        if (_known is not null) return _known;
        var roles = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in await RoleSpellingsAsync(ct)) if (seen.Add(role)) roles.Add(role);
        return _known = [.. roles.Order(StringComparer.OrdinalIgnoreCase), Nothing];
    }

    /// <summary>
    /// Every spelling of a role name the system holds after start-up, in the order <see cref="KnownRolesAsync"/> reads them (duplicates kept): SQL Server compares them without case, so two
    /// spellings of one name are one role there (and must be one spelling here, where the in-memory database compares them exactly).
    /// </summary>
    public async Task<IReadOnlyList<string>> RoleSpellingsAsync(CancellationToken ct = default)
    {
        var roles = new List<string>();
        void Add(string? role) { if (!string.IsNullOrWhiteSpace(role)) roles.Add(role.Trim()); }
        void AddAll(IEnumerable<string>? list) { foreach (var r in list ?? []) Add(r); }

        Add(PEMS.Persistence.Identity.SystemRoles.SystemAdmin);
        AddAll(world.Db.Roles.Select(r => r.Name!).ToList());
        foreach (var set in await world.Store.ListPublishedAsync("permission-set", SurfaceWorld.AppKey, ct))
        {
            if (JsonNode.Parse(set.PayloadJson) is not JsonObject root) continue;
            foreach (var r in (root["roles"] as JsonArray ?? []).OfType<JsonObject>()) Add(Str(r["name"]));
            foreach (var g in (root["grants"] as JsonArray ?? []).OfType<JsonObject>()) foreach (var r in g["roles"] as JsonArray ?? []) Add(Str(r));
        }
        AddAll(world.Db.RolePermissions.Select(r => r.RoleName).ToList());
        AddAll(world.Db.RoleModuleActions.Select(r => r.RoleName).ToList());
        foreach (var d in await world.Store.ListPublishedAsync(SlugKinds.Workflow, SurfaceWorld.AppKey, ct))
        {
            if (WorkflowDefinitionApplier.IsModelWorkflow(d.PayloadJson)) { foreach (var t in ModelFlow.Parse(d.Key, d.PayloadJson)?.Transitions ?? []) AddAll(t.Roles); continue; }
            if (ShippedWorkflow.Parse(d.PayloadJson).Workflow is { } shipped) foreach (var s in shipped.Stages) { AddAll(s.ResponsibleRole?.Split(',')); AddAll(s.EscalationRole?.Split(',')); }   // a stage names its roles as one comma-separated text
        }
        foreach (var h in world.Handlers.Values) AddAll(h.AllowedRoles);
        foreach (var p in world.GridProviders) AddAll(p.AllowedRoles);
        foreach (var p in world.OptionsProviders) AddAll(p.AllowedRoles);
        foreach (var t in await world.Services.GetRequiredService<RecordTypeRegistry>().AllAsync(ct)) { AddAll(t.ReadRoles); AddAll(t.WriteRoles); }
        foreach (var e in world.Entities.Names.Select(world.Entities.Get).OfType<EntityRegistration>()) { AddAll(e.ReadRoles); AddAll(e.WriteRoles); }
        AddAll(world.Db.DefinitionGrants.Select(g => g.RoleName).ToList());
        return roles;
    }

    private async Task<JsonObject> RolesAsync(SortedDictionary<string, JsonObject> addresses, JsonObject menus, IReadOnlyList<(string Key, ModelFlow Flow)> flows, CancellationToken ct)
    {
        var result = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        var registry = world.Services.GetRequiredService<RecordTypeRegistry>();
        var flowTypes = new List<(string Key, ModelFlow Flow, RecordType? Type)>();
        foreach (var (key, flow) in flows) flowTypes.Add((key, flow, await registry.GetAsync(flow.ModelKey, ct)));
        foreach (var role in await KnownRolesAsync(ct))
        {
            IReadOnlyCollection<string> roles = role == Nothing ? [] : [role];
            var may = new SortedDictionary<string, bool>(StringComparer.Ordinal);
            foreach (var (address, entry) in addresses)
                if (entry["found"] is null && Str(entry["kind"]) is "page" or "form" or "action" or "data-source")
                    may[address] = await MayAsync(address, entry, roles, ct);
            foreach (var (address, entry) in addresses)
                if (entry["found"] is null && Str(entry["kind"]) is "slug" or "api" && Host(entry) is { } host)
                    may[address] = may.GetValueOrDefault(host);
            var shows = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
            foreach (var (address, entry) in addresses)
                if (Str(entry["kind"]) == "page" && entry["found"] is null && may.GetValueOrDefault(address))
                    shows[address] = ReadsRoles(entry)
                        ? await ShowsAsync(Str(entry["key"])!, roles, _renderer, ct)
                        : (await ByAnswersAsync("shows " + address, roles, () => ShowsAsync(Str(entry["key"])!, roles, world.Renderer(), ct))).DeepClone();
            var steps = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
            foreach (var (key, flow, type) in flowTypes)
                if (type is not null)
                    foreach (var t in flow.Transitions.Where(t => !t.Retired))
                        if (await ModelFlows.RefusalAsync(world.Services, type, t, roles, ct) is null) steps[key + " " + t.Slug] = true;
            if (menus.Count > 0 && !_visibleMenu.ContainsKey(role)) _visibleMenu[role] = await VisibleMenuAsync(roles);
            var menu = menus.Count == 0 ? [] : _visibleMenu[role].Where(k => menus.ContainsKey(k)).ToList();
            if (!may.Any(p => p.Value) && menu.Count == 0 && steps.Count == 0) continue;   // the role reaches nothing of the group
            result[role] = new JsonObject
            {
                ["may"] = Obj(may.Where(p => p.Value).Select(p => (p.Key, (JsonNode?)true))),
                ["shows"] = Obj(shows),
                ["menu"] = Obj(menu.Select(k => (k, (JsonNode?)true))),
                ["steps"] = steps.Count == 0 ? null : Obj(steps),
            };
        }
        return Obj(result);
    }

    /// <summary>Whether these roles may open or run an address: the pipeline for pages and forms, and the executors' own access decisions (with the handler's or provider's gate) for the rest.</summary>
    private async Task<bool> MayAsync(string address, JsonObject entry, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var key = Str(entry["key"])!;
        switch (Str(entry["kind"]))
        {
            case "page":   // the pipeline decides by the product's access alone
                return await ByAnswersAsync("may " + address, roles, async () => (await _pipeline.RunAsync(Request("page", key, roles), ct)).Ok);
            case "form":
            {
                var mode = Str(entry["mode"])!;
                var parameters = new Dictionary<string, string>(StringComparer.Ordinal) { [FormModes.Parameter] = mode };
                if (mode == FormModes.Edit) parameters["id"] = "1";
                return await ByAnswersAsync("may " + address, roles, async () => (await _pipeline.RunAsync(Request("form", address[3..].Split('/', 2)[0], roles, parameters), ct)).Ok);
            }
            case "action":
                return await _actions.AccessAsync(key, new ActionInvocation(new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = "1" }, SurfaceWorld.Culture, roles, SurfaceWorld.Probe),
                    SurfaceWorld.AppKey, ct) == ActionAccess.Allowed;
            case "data-source" when Str(entry["serves"]) == "grid":
                return await _data.AccessAsync(key, SurfaceWorld.Culture, roles, SurfaceWorld.Probe, SurfaceWorld.AppKey, ct) == DataStatus.Ok;
            case "data-source":
                return await _options.AccessAsync(key, Request("form", "surface-probe", roles), ct) == OptionsAccess.Allowed;
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether a page reads the user's roles itself (a <c>visible</c> expression over <c>user</c>): then what it shows is not decided by the product's access alone and it is rendered for every role.
    /// A traced render gets a new renderer (the shared one keeps its own answers, which a trace would not see).
    /// </summary>
    private static bool ReadsRoles(JsonObject page)
        => (page["parts"] as JsonObject ?? []).Any(p => Str(p.Value?["visible"]) is { } v && v.Contains("user", StringComparison.OrdinalIgnoreCase));

    /// <summary>The parts the page renderer shows this user (it passed their visible expression and permission), with the row actions it kept.</summary>
    private async Task<JsonObject> ShowsAsync(string key, IReadOnlyCollection<string> roles, PageRenderer renderer, CancellationToken ct)
    {
        var request = Request("page", key, roles);
        var result = await _pipeline.RunAsync(request, ct);
        var shown = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        if (!result.Ok) return Obj(shown);
        var observer = new Observer();
        await renderer.RenderAsync(result.Resolved!, request, CultureInfo.GetCultureInfo(SurfaceWorld.Culture), observer, ct);
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, _, _, options, hiddenBy) in observer.Parts)
        {
            var name = Unique(names, id);
            names[name] = 0;
            if (hiddenBy is not null) continue;
            var actions = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
            foreach (var column in (options["columns"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var i = 0;
                foreach (var a in (column["actions"] as JsonArray ?? []).OfType<JsonObject>()) actions[Unique(actions, RowActionName(a, i++))] = true;
            }
            shown[name] = actions.Count > 0 ? Obj(actions) : true;
        }
        return Obj(shown);
    }

    /// <summary>The sidebar items the product's sidebar builder shows these roles (the rules, the overrides and the sections without a visible link left out).</summary>
    private async Task<IReadOnlyList<string>> VisibleMenuAsync(IReadOnlyCollection<string> roles)
    {
        var s = world.Services;
        var accessControl = s.GetRequiredService<PEMS.Application.Interfaces.IAccessControlService>();
        var builder = new PEMS.Web.Navigation.DynamicSidebarBuilder(s.GetRequiredService<PEMS.Application.Interfaces.INavigationMenuService>(),
            new PEMS.Web.Security.NavigationVisibilityResolver(new PEMS.Persistence.Services.NavigationVisibilityOverrideService(world.Db), accessControl),
            s.GetRequiredService<PEMS.Application.Interfaces.IPermissionService>(), s.GetRequiredService<PEMS.Application.Interfaces.IRoleModuleActionService>(),
            new PEMS.Web.Security.ReplenishmentAvailability(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()), null, world.Modules);
        var user = new ClaimsPrincipal(new ClaimsIdentity(roles.Select(r => new Claim(ClaimTypes.Role, r)).Append(new Claim(ClaimTypes.Name, SurfaceWorld.Probe)), "surface"));
        var nodes = await builder.BuildAsync(user, roles.ToList(), new PEMS.Web.Navigation.SidebarRouteContext(null, "", ""), i => i.ExternalPath, k => k);
        return nodes.SelectMany(n => new[] { n }.Concat(n.Descendants())).Select(n => n.Key).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    // ------------------------------------------------------------------ JSON helpers

    internal static string? Str(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;

    private static JsonArray Sorted(IEnumerable<string> values) => new(values.Order(StringComparer.Ordinal).Select(v => (JsonNode?)v).ToArray());

    private static JsonObject? Pair(string? en, string? fa) => en is null && fa is null ? null : new JsonObject { ["en"] = en, ["fa"] = fa };

    /// <summary>A text as fa and en: an object of languages (other languages kept), or one plain text.</summary>
    private static JsonNode? TextOf(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.Where(p => Str(p.Value) is not null).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)Str(p.Value)))),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => (string?)v,
        _ => null,
    };

    private static JsonNode? Text(string? titleJson) => ModelTexts.Parse(titleJson) is { } t ? TextOf(t) : null;

    private static JsonObject Obj(IEnumerable<(string Key, JsonNode? Value)> pairs) => new(pairs.Select(p => KeyValuePair.Create(p.Key, p.Value)));

    private static JsonObject Obj(IEnumerable<KeyValuePair<string, JsonNode?>> pairs) => new(pairs);

    /// <summary>The surface as it is written: object keys sorted (ordinal), nulls left out, arrays as they are (an order list keeps its order).</summary>
    public static JsonNode? Canonical(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.Where(p => p.Value is not null).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Canonical(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Canonical).ToArray()),
        null => null,
        _ => node.DeepClone(),
    };
}
