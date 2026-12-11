using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Workflow;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>
/// SCRUM-1283 (E1 step 0, "nothing lost" as a test): the resolved surface of one module, read through the product's own resolution path (<see cref="SurfaceWorld"/>), never through a copy
/// of its rules. Generic: nothing here knows a module. The surface is a JSON object with sorted keys and no hashes, timestamps or ids:
/// <list type="bullet">
/// <item><c>addresses</c>: every address a user can reach, keyed by the address (<c>/p/k</c>, <c>/f/k</c>, <c>/f/k/{id}</c>, <c>/a/k</c>, <c>/d/k</c>, the slug addresses <c>/m/x...</c>,
/// <c>GET /api/m/x...</c>, <c>redirect /Old/Path</c>), with its kind, key, permission, handler or provider, and for pages the parts, grid columns, row actions and links, for forms the fields;</item>
/// <item><c>workflows</c>: statuses and transitions with roles; <c>menus</c>: the sidebar items with their rules;</item>
/// <item><c>roles</c>: per role of the module (the roles its permission sets name, and <c>(nothing)</c>, a user with no role): the addresses it may open or run (<c>may</c>), the parts and
/// row actions the page renderer shows it (<c>shows</c>) and the sidebar items it sees (<c>menu</c>).</item>
/// </list>
/// The candidate addresses are the module's own definitions (by the module key rule of <see cref="ModuleSwitch"/>), the addresses the model store derives for its models and screens, the
/// API routes of <see cref="PEMS.Web.Controllers.ModelApiController"/>, the redirects of the route table, and every address of the module that a resolved page, form or action names
/// (followed until no new one is found). A derived candidate that resolves to nothing is left out; a named one that resolves to nothing is kept with <c>found: false</c> (a broken link).
/// </summary>
internal sealed class SurfaceExtractor(SurfaceWorld world)
{
    public const string Nothing = "(nothing)";

    private static readonly Regex HostLink = new(@"(?<![A-Za-z0-9_])/(?<kind>[afpd])/(?<key>[a-z0-9][a-z0-9._-]*)(?<rest>/\{|/\{\{|/[0-9])?", RegexOptions.Compiled);
    private static readonly Regex Placeholder = new(@"\{\{[^}]*\}\}|\{[^}]*\}", RegexOptions.Compiled);

    /// <summary>
    /// The module of a definition key, by the rule of <see cref="ModuleSwitch.IsDisabled"/>: the key is the module key or starts with it and a hyphen or a dot. ModuleSwitch refuses to name the system
    /// module admin (it can never be switched off), so the rule is read here; <c>SurfaceParityTests</c> checks that it agrees with ModuleSwitch for every other module and every shipped key.
    /// </summary>
    public static bool Member(string? key, string module)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        var k = key.Trim().ToLowerInvariant();
        return k == module || k.StartsWith(module + "-", StringComparison.Ordinal) || k.StartsWith(module + ".", StringComparison.Ordinal);
    }

    /// <summary>The module of an address: the key after <c>/p/ /f/ /a/ /d/</c>, else the first slug of a slug address (<see cref="ModuleSwitch.ModuleOfAddress"/>, admin read the same way).</summary>
    public static bool MemberPath(string? path, string module)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Trim();
        var cut = p.IndexOfAny(['?', '#']);
        if (cut >= 0) p = p[..cut];
        foreach (var prefix in new[] { "/p/", "/f/", "/a/", "/d/" })
        {
            var at = p.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (at >= 0) return Member(Uri.UnescapeDataString(p[(at + prefix.Length)..].Split('/', 2)[0]), module);
        }
        if (ModuleSwitch.ModuleOfAddress(p) is { } m) return m == module;
        var segments = p.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var first = segments.Length > 0 && segments[0] == "api" ? segments.ElementAtOrDefault(1) : segments.ElementAtOrDefault(0);
        return first == module;
    }

    /// <summary>
    /// The API routes of a model and what each runs, read from the attributes of <see cref="PEMS.Web.Controllers.ModelApiController"/>; the runner of each action method is named here because the
    /// controller writes it in its body (<c>SurfaceParityTests</c> fails when the controller gains a method this map does not name).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> ApiRunners = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["List"] = "/d/{model}", ["One"] = "/d/{model}", ["Export"] = "/a/{model}.export", ["Create"] = "/a/{model}.save", ["Update"] = "/a/{model}.save", ["Delete"] = "/a/{model}.delete",
        ["Transition"] = "/a/{model}." + ModelDefaults.TransitionSuffix,
    };

    public static IReadOnlyList<(string Method, string Verb, string Template)> ApiRoutes()
    {
        var type = typeof(PEMS.Web.Controllers.ModelApiController);
        var root = type.GetCustomAttribute<RouteAttribute>()!.Template;
        var list = new List<(string, string, string)>();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            foreach (var verb in method.GetCustomAttributes<HttpMethodAttribute>())
                list.Add((method.Name, verb.HttpMethods.Single(), (root + "/" + verb.Template).TrimEnd('/')));
        return list;
    }

    private static string ApiAddress(string verb, string template, string module, string model)
    {
        var path = Regex.Replace(template, @"\{(\w+)(:[^}]*)?\}", m => m.Groups[1].Value switch { "module" => module, "model" => model, var name => "{" + name + "}" });
        return verb + " /" + path;
    }

    // ------------------------------------------------------------------ the surface

    public async Task<JsonObject> ExtractAsync(string module, CancellationToken ct = default)
    {
        var addresses = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
        var named = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string address, bool isNamed)
        {
            if (isNamed) named.Add(address);
            if (seen.Add(address)) queue.Enqueue(address);
        }

        async Task<IReadOnlyList<PublishedDefinition>> MembersAsync(string kind) => (await world.Store.ListPublishedAsync(kind, SurfaceWorld.AppKey, ct)).Where(d => Member(d.Key, module)).ToList();

        // the module's own definitions
        foreach (var d in await MembersAsync("page")) Add("/p/" + d.Key, true);
        foreach (var d in await MembersAsync("form")) { Add("/f/" + d.Key, true); Add("/f/" + d.Key + "/{id}", false); }
        foreach (var d in await MembersAsync("action")) Add("/a/" + d.Key, true);
        foreach (var d in await MembersAsync("data-source")) Add("/d/" + d.Key, true);

        // the models and screens: what the model store derives and the slug addresses of ModelAddresses
        var models = (await MembersAsync(SlugKinds.Model)).Select(d => d.Key).Order(StringComparer.Ordinal).ToList();
        var screens = (await MembersAsync(SlugKinds.Screen)).Select(d => d.Key).Order(StringComparer.Ordinal).ToList();
        var api = new List<(string Address, string Runs)>();
        foreach (var key in models)
        {
            if (!RecordSql.IsModelKey(key, out var m, out var x)) continue;
            foreach (var suffix in new[] { "", "." + ModelDefaults.DetailSuffix }) Add("/p/" + key + suffix, false);
            Add("/f/" + key, false); Add("/f/" + key + "/{id}", false);
            foreach (var suffix in new[] { "", "." + ModelDefaults.OptionsSuffix, "." + ModelDefaults.WorkflowSuffix }) Add("/d/" + key + suffix, false);
            foreach (var verb in ModelDefaults.Actions.Append(ModelDefaults.TransitionSuffix)) Add("/a/" + key + "." + verb, false);
            foreach (var slug in new[] { "/" + m + "/" + x, "/" + m + "/" + x + "/new", "/" + m + "/" + x + "/{id}", "/" + m + "/" + x + "/{id}/edit" }) Add(slug, false);
            foreach (var (method, verb, template) in ApiRoutes())
                api.Add((ApiAddress(verb, template, m, x), ApiRunners.TryGetValue(method, out var runs) ? runs.Replace("{model}", key, StringComparison.Ordinal) : "?" + method));
        }
        foreach (var key in screens)
        {
            var parts = key.Split('.');
            Add("/p/" + key, false); Add("/f/" + key, false); Add("/f/" + key + "/{id}", false);
            Add("/" + string.Join('/', parts), false);
        }

        // follow what the resolved definitions name
        while (queue.Count > 0)
        {
            var address = queue.Dequeue();
            var entry = await ResolveAsync(address, ct);
            if (entry is null) continue;
            addresses[address] = entry;
            foreach (var next in Named(entry, module)) Add(next, true);
        }
        foreach (var address in named.Where(a => !addresses.ContainsKey(a)))
            addresses[address] = new JsonObject { ["kind"] = KindOf(address), ["found"] = false };
        // the API of each model runs a data source or an action: found when that one is
        foreach (var (address, runs) in api)
            if (addresses.TryGetValue(runs, out var target) && target["found"] is null) addresses[address] = new JsonObject { ["kind"] = "api", ["runs"] = runs };
        // the redirects of the route table that lead into the module
        foreach (var (address, redirect) in await RedirectsAsync(module, ct)) addresses[address] = redirect;

        // the slug and API addresses carry no permission of their own: what they open decides
        var surface = new JsonObject
        {
            ["module"] = module,
            ["shippedOff"] = world.ShippedOff.Contains(module) ? true : null,
            ["addresses"] = Obj(addresses.Select(p => (p.Key, (JsonNode?)p.Value))),
            ["workflows"] = await WorkflowsAsync(module, ct),
            ["menus"] = await MenusAsync(module),
            // what the product's appliers reported about the module's definitions when the world was built (a grant to a role that does not exist, say): a fix shows as a change
            ["appliers"] = Obj(world.Problems.Where(p => Regex.Matches(p, @"[a-z][a-z0-9._-]+").Any(m => Member(m.Value, module) && p.Contains(" " + m.Value + ":", StringComparison.Ordinal)))
                .Distinct().Order(StringComparer.Ordinal).Select(p => (p, (JsonNode?)true))),
        };
        surface["roles"] = await RolesAsync(module, addresses, (JsonObject)surface["menus"]!, ct);
        return (JsonObject)Canonical(surface)!;
    }

    private static string KindOf(string address) => address switch
    {
        _ when address.StartsWith("/p/", StringComparison.Ordinal) => "page",
        _ when address.StartsWith("/f/", StringComparison.Ordinal) => "form",
        _ when address.StartsWith("/a/", StringComparison.Ordinal) => "action",
        _ when address.StartsWith("/d/", StringComparison.Ordinal) => "data-source",
        _ => "slug",
    };

    private async Task<JsonObject?> ResolveAsync(string address, CancellationToken ct)
    {
        var key = address.Length > 3 ? address[3..].Split('/', 2)[0] : "";
        return KindOf(address) switch
        {
            "page" => await PageAsync(key, ct),
            "form" => await FormAsync(key, address.EndsWith("/{id}", StringComparison.Ordinal) ? FormModes.Edit : FormModes.Create, ct),
            "action" => await ActionAsync(key, ct),
            "data-source" => await DataSourceAsync(key, ct),
            _ => await SlugAsync(address, ct),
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
        var result = await world.Pipeline(open: true).RunAsync(Request("page", key, []), ct);
        if (!result.Ok) return null;
        var payload = (JsonObject)result.Resolved!.Payload;
        var entry = new JsonObject
        {
            ["kind"] = "page", ["key"] = key, ["title"] = Text(result.Resolved.Source.TitleJson),
            ["permission"] = Str(payload["permission"]), ["layout"] = Str(payload["layout"]), ["template"] = Str(payload["template"]), ["route"] = Str(payload["route"]),
            ["public"] = payload["public"] is JsonValue pub && pub.GetValueKind() == JsonValueKind.True ? true : null,
        };
        var observer = new Observer();
        var rendered = await world.Renderer(open: true).RenderAsync(result.Resolved, Request("page", key, []), CultureInfo.GetCultureInfo(SurfaceWorld.Culture), observer, ct);
        var parts = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var (id, component, instance, _, _) in observer.Parts)
        {
            var name = Unique(parts, id);
            parts[name] = Part(component, instance);
        }
        entry["parts"] = Obj(parts);
        entry["partOrder"] = new JsonArray(observer.Parts.Select(p => (JsonNode?)p.Id).Distinct().ToArray());
        if (rendered.Problems.Count > 0) entry["problems"] = Obj(rendered.Problems.Select(StableProblem).Distinct().Order(StringComparer.Ordinal).Select(p => (p, (JsonNode?)true)));
        return entry;
    }

    /// <summary>A render problem without the parts that change with the data (none today): kept as it is, sorted, so a new problem shows in the diff.</summary>
    private static string StableProblem(string problem) => problem;

    private static string Unique<T>(IDictionary<string, T> map, string id)
    {
        var name = id;
        for (var n = 2; map.ContainsKey(name); n++) name = id + "#" + n.ToString(CultureInfo.InvariantCulture);
        return name;
    }

    /// <summary>One part: its component, the permission and visible expression it names, its grid columns or record fields, its row actions and the addresses it links to.</summary>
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
                var described = new JsonObject
                {
                    ["header"] = TextOf(item["header"] ?? item["label"]), ["type"] = Str(item["type"]) ?? Str(item["kind"]),
                    ["permission"] = Str(item["permission"]),
                };
                if (item["actions"] is JsonArray actions) part["rowActions"] = RowActions(actions);
                map[name] = described;
            }
            part[list] = Obj(map);
            part[list == "columns" ? "columnOrder" : "fieldOrder"] = order;
        }
        var links = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        Links(options, "", links);
        if (links.Count > 0) part["links"] = Obj(links);
        return part;
    }

    private static JsonObject RowActions(JsonArray actions)
    {
        var map = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        var i = 0;
        foreach (var a in actions.OfType<JsonObject>())
        {
            var name = Unique(map, RowActionName(a, i++));
            map[name] = new JsonObject
            {
                ["url"] = Str(a["url"]) ?? Str(a["href"]), ["method"] = Str(a["method"]), ["permission"] = Str(a["permission"]), ["label"] = TextOf(a["label"]),
                ["confirm"] = a["confirm"] is null ? null : true,
            };
        }
        return Obj(map);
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
        var result = await world.Pipeline(open: true).RunAsync(Request("form", key, [], parameters), ct);
        if (!result.Ok) return null;
        var payload = (JsonObject)result.Resolved!.Payload;
        var fields = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        var order = new JsonArray();
        foreach (var f in (payload["fields"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var name = Unique(fields, Str(f["name"]) ?? "?");
            order.Add(name);
            fields[name] = new JsonObject
            {
                ["type"] = Str(f["kind"]) ?? Str(f["type"]), ["label"] = TextOf(f["label"]),
                ["required"] = Flag(f["required"]), ["readOnly"] = Flag(f["readOnly"]), ["hidden"] = Flag(f["hidden"]),
                ["options"] = OptionsOf(f),
            };
        }
        return new JsonObject
        {
            ["kind"] = "form", ["key"] = result.Resolved.Source.Key, ["mode"] = mode, ["title"] = TextOf(payload["title"]) ?? Text(result.Resolved.Source.TitleJson),
            ["permission"] = Str(payload["permission"]), ["submits"] = Str(payload["actionKey"]) is { } submits ? "/a/" + submits : null,
            ["fields"] = Obj(fields), ["fieldOrder"] = order,
        };
    }

    /// <summary>Where a field's choices come from: <c>from:{data source}</c>, or the values of its own list.</summary>
    private static JsonNode? OptionsOf(JsonObject field)
    {
        if (Str(field["optionsFrom"]) is { } from) return "from:" + from;
        if (field["options"] is JsonArray list)
            return new JsonArray(list.Select(o => (JsonNode?)(o is JsonObject item ? Str(item["value"]) ?? item.ToJsonString() : o?.ToJsonString())).ToArray());
        return null;
    }

    private async Task<JsonObject?> ActionAsync(string key, CancellationToken ct)
    {
        var root = await world.Actions().ResolveAsync(key, SurfaceWorld.AppKey, ct);
        if (root is null) return null;
        var handler = Str(root["handler"]);
        var roles = handler is not null && world.Handlers.TryGetValue(handler, out var h) && h.AllowedRoles is { } allowed
            ? new JsonArray(allowed.Order(StringComparer.Ordinal).Select(r => (JsonNode?)r).ToArray()) : null;
        return new JsonObject
        {
            ["kind"] = "action", ["key"] = key, ["handler"] = handler, ["handlerRoles"] = roles, ["handlerKnown"] = handler is not null && world.Handlers.ContainsKey(handler) ? null : false,
            ["permission"] = Str(root["permission"]), ["stepUp"] = root["stepUp"] is null ? null : true, ["redirect"] = Str(root["redirect"]),
            ["success"] = TextOf(root["success"]), ["parameters"] = root["parameters"]?.DeepClone(),
        };
    }

    private async Task<JsonObject?> DataSourceAsync(string key, CancellationToken ct)
    {
        var published = await world.Store.GetPublishedAsync("data-source", key, SurfaceWorld.AppKey, ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root) return null;
        var provider = Str(root["provider"]);
        return new JsonObject
        {
            ["kind"] = "data-source", ["key"] = key, ["serves"] = Str(root["kind"]), ["provider"] = provider,
            ["providerRoles"] = Roles(provider), ["permission"] = Str(root["permission"]), ["parameters"] = root["parameters"]?.DeepClone(), ["items"] = root["items"]?.DeepClone(),
        };
    }

    private JsonArray? Roles(string? provider)
    {
        IReadOnlyCollection<string>? roles = world.GridProviders.FirstOrDefault(p => p.Key == provider)?.AllowedRoles ?? world.OptionsProviders.FirstOrDefault(p => p.Key == provider)?.AllowedRoles;
        return roles is null ? null : new JsonArray(roles.Order(StringComparer.Ordinal).Select(r => (JsonNode?)r).ToArray());
    }

    /// <summary>A slug address: the host address <see cref="ModelAddresses"/> maps it to (the middleware's own rewrite), with the id written as <c>{id}</c>.</summary>
    private async Task<JsonObject?> SlugAsync(string address, CancellationToken ct)
    {
        var path = address.Replace("{id}", "1", StringComparison.Ordinal);
        if (ModelAddresses.Segments(path) is not { } segments) return null;
        var target = await ModelAddresses.RewriteAsync(segments,
            async k => await world.Store.GetPublishedAsync(SlugKinds.Model, k, SurfaceWorld.AppKey, ct) is not null,
            async k => await world.Store.GetPublishedAsync(SlugKinds.Screen, k, SurfaceWorld.AppKey, ct) is { } s ? (true, ModelAddresses.IsForm(s.PayloadJson)) : (false, false));
        if (target is null) return null;
        if (address.Contains("{id}", StringComparison.Ordinal)) target = target.Replace("id=1", "id={id}", StringComparison.Ordinal).Replace("/1", "/{id}", StringComparison.Ordinal);
        return new JsonObject { ["kind"] = "slug", ["target"] = target };
    }

    /// <summary>The address a slug or API address leads to in the address list (<c>/p/k?id={id}</c> is the page <c>/p/k</c>; <c>/f/k/{id}</c> is the edit form).</summary>
    private static string? Host(JsonObject entry)
    {
        var target = Str(entry["target"]) ?? Str(entry["runs"]);
        return target?.Split('?', 2)[0];
    }

    /// <summary>The addresses of the module that a resolved page, form or action names: <c>/a/ /f/ /p/ /d/</c> links, slug addresses, <c>actionKey</c>, <c>optionsFrom</c> and <c>dataSource</c>.</summary>
    private static IEnumerable<string> Named(JsonObject entry, string module)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        if (Host(entry) is { } host && MemberPath(host, module)) found.Add(host);
        void Walk(JsonNode? node, string? property)
        {
            switch (node)
            {
                case JsonObject o: foreach (var (name, value) in o) Walk(value, name); break;
                case JsonArray a: foreach (var item in a) Walk(item, property); break;
                case JsonValue v when v.GetValueKind() == JsonValueKind.String && (string?)v is { Length: > 0 } s:
                    if (property is "actionKey" && Member(s, module)) found.Add("/a/" + s);
                    if (property is "optionsFrom" or "dataSource" && Member(s, module)) found.Add("/d/" + s);
                    if (s.StartsWith("from:", StringComparison.Ordinal) && Member(s[5..], module)) found.Add("/d/" + s[5..]);
                    foreach (Match m in HostLink.Matches(s))
                    {
                        var key = m.Groups["key"].Value.TrimEnd('.', '-');
                        if (!Member(key, module)) continue;
                        var kind = m.Groups["kind"].Value;
                        found.Add("/" + kind + "/" + key + (kind == "f" && m.Groups["rest"].Success ? "/{id}" : ""));
                    }
                    if (s[0] == '/' && !s.StartsWith("/api/", StringComparison.Ordinal))
                    {
                        var path = Placeholder.Replace(s.Split('?', '#')[0], "1");
                        if (ModelAddresses.Segments(path) is { } segments && segments[0] == module)
                            found.Add("/" + string.Join('/', segments.Select(g => g.All(char.IsDigit) ? "{id}" : g)));
                    }
                    break;
            }
        }
        Walk(entry, null);
        return found;
    }

    // ------------------------------------------------------------------ redirects, workflows, menus

    private async Task<IReadOnlyList<(string Address, JsonObject Redirect)>> RedirectsAsync(string module, CancellationToken ct)
    {
        var table = world.Routes();
        var result = new List<(string, JsonObject)>();
        var rows = new List<(string Pattern, IReadOnlyList<string> FromQuery, string? Target)>();
        foreach (var r in await world.Store.ListPublishedAsync("route", SurfaceWorld.AppKey, ct))
            if (JsonNode.Parse(r.PayloadJson) is JsonObject root)
                foreach (var row in RouteDefinitionKind.Rows(root))
                    if (Str(row["pattern"]) is { } pattern) rows.Add((pattern, RouteDefinitionKind.FromQuery(row), Str(row["target"])));
        foreach (var p in await world.Store.ListPublishedAsync("page", SurfaceWorld.AppKey, ct))
            if (JsonNode.Parse(p.PayloadJson) is JsonObject root && Str(root["route"]) is { } route) rows.Add((route.Trim('/'), [], "/p/" + p.Key));
        foreach (var (pattern, fromQuery, declared) in rows)
        {
            // the sample request of the row: every {name} is 1, a catch-all is empty; the table itself says where it goes (an earlier row may win)
            var path = "/" + Regex.Replace(pattern, @"\{\*[^}]*\}", "").Replace("//", "/", StringComparison.Ordinal);
            path = Regex.Replace(path, @"\{[^}]*\}", "1").TrimEnd('/');
            var query = fromQuery.Count == 0 ? null : "?" + string.Join('&', fromQuery.Select(n => n + "=1"));
            var match = await table.MatchAsync(path.Length == 0 ? "/" : path, query, SurfaceWorld.AppKey, ct);
            if (!MemberPath(declared, module) && !MemberPath(match?.Location, module)) continue;
            var address = "redirect /" + pattern + (fromQuery.Count == 0 ? "" : "?" + string.Join('&', fromQuery.Select(n => n + "={" + n + "}")));
            result.Add((address, new JsonObject
            {
                ["kind"] = "redirect", ["declared"] = declared, ["sample"] = path + query, ["goesTo"] = match?.Location, ["permanent"] = match?.Permanent == true ? true : null,
            }));
        }
        return result;
    }

    private async Task<JsonObject> WorkflowsAsync(string module, CancellationToken ct)
    {
        var result = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var d in (await world.Store.ListPublishedAsync(SlugKinds.Workflow, SurfaceWorld.AppKey, ct)).Where(d => Member(d.Key, module)))
        {
            if (WorkflowDefinitionApplier.IsModelWorkflow(d.PayloadJson))
            {
                if (ModelFlow.Parse(d.Key, d.PayloadJson) is not { } flow) { result[d.Key] = new JsonObject { ["kind"] = "model", ["parses"] = false }; continue; }
                RecordSql.IsModelKey(d.Key, out var m, out var x);
                result[d.Key] = new JsonObject
                {
                    ["kind"] = "model",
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

    private async Task<JsonObject> MenusAsync(string module)
    {
        var menu = world.Services.GetRequiredService<PEMS.Application.Interfaces.INavigationMenuService>();
        var result = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var item in await menu.GetAllForAdminAsync())
        {
            var url = item.ExternalPath ?? (item.Controller is null ? null : "/" + string.Join('/', new[] { item.Area, item.Controller, item.Action }.Where(s => !string.IsNullOrEmpty(s))));
            if (!Member(item.Key, module) && !MemberPath(url, module)) continue;
            result[item.Key] = new JsonObject
            {
                ["kind"] = item.Kind, ["parent"] = item.ParentKey, ["order"] = item.SortOrder, ["title"] = Pair(item.TitleEn, item.TitleFa), ["titleKey"] = item.TitleKey,
                ["rule"] = item.VisibilityRule, ["url"] = url, ["active"] = item.IsActive ? null : false,
            };
        }
        return Obj(result);
    }

    // ------------------------------------------------------------------ the access matrix

    /// <summary>The roles of the module: the roles its permission sets declare or grant, and a user with no role.</summary>
    public async Task<IReadOnlyList<string>> RolesOfAsync(string module, CancellationToken ct = default)
    {
        var roles = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var set in (await world.Store.ListPublishedAsync("permission-set", SurfaceWorld.AppKey, ct)).Where(d => Member(d.Key, module)))
        {
            if (JsonNode.Parse(set.PayloadJson) is not JsonObject root) continue;
            foreach (var r in (root["roles"] as JsonArray ?? []).OfType<JsonObject>()) if (Str(r["name"]) is { } name) roles.Add(name);
            foreach (var g in (root["grants"] as JsonArray ?? []).OfType<JsonObject>())
                foreach (var r in (g["roles"] as JsonArray ?? [])) if (Str(r) is { } name) roles.Add(name);
        }
        return [.. roles, Nothing];
    }

    private async Task<JsonObject> RolesAsync(string module, SortedDictionary<string, JsonObject> addresses, JsonObject menus, CancellationToken ct)
    {
        var result = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var role in await RolesOfAsync(module, ct))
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
                    shows[address] = await ShowsAsync(Str(entry["key"])!, roles, ct);
            result[role] = new JsonObject
            {
                ["may"] = Obj(may.Where(p => p.Value).Select(p => (p.Key, (JsonNode?)true))),
                ["shows"] = Obj(shows),
                ["menu"] = Obj((await VisibleMenuAsync(roles)).Where(k => menus.ContainsKey(k)).Select(k => (k, (JsonNode?)true))),
            };
        }
        return Obj(result);
    }

    private async Task<bool> MayAsync(string address, JsonObject entry, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var key = Str(entry["key"])!;
        switch (Str(entry["kind"]))
        {
            case "page":
                return (await world.Pipeline().RunAsync(Request("page", key, roles), ct)).Ok;
            case "form":
            {
                var mode = Str(entry["mode"])!;
                var parameters = new Dictionary<string, string>(StringComparer.Ordinal) { [FormModes.Parameter] = mode };
                if (mode == FormModes.Edit) parameters["id"] = "1";
                return (await world.Pipeline().RunAsync(Request("form", address[3..].Split('/', 2)[0], roles, parameters), ct)).Ok;
            }
            case "action":
            {
                var run = await world.Actions().RunAsync(key, new ActionInvocation(new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = "1" }, SurfaceWorld.Culture, roles, SurfaceWorld.Probe), SurfaceWorld.AppKey, ct);
                return run.Status is ActionStatus.Ok or ActionStatus.Refused or ActionStatus.StepUpRequired;
            }
            case "data-source" when Str(entry["serves"]) == "grid":
            {
                var data = await world.Data().QueryAsync(key, [], SurfaceWorld.Culture, roles, SurfaceWorld.Probe, SurfaceWorld.AppKey, ct);
                return data.Status is DataStatus.Ok or DataStatus.Invalid;
            }
            case "data-source":
            {
                // a list of options is read by the form host's hydrator: a probe form with one field that takes its options from this source
                var probe = new ResolvedDefinition(new PublishedDefinition("form", "surface-probe", SurfaceWorld.AppKey, 1, "{}", "probe"),
                    new JsonObject { ["fields"] = new JsonArray(new JsonObject { ["name"] = "probe", ["optionsFrom"] = key }) });
                await world.OptionsHydrator().HydrateAsync(probe, Request("form", "surface-probe", roles), ct);
                var problems = probe.Hydrated[FormOptionsHydrator.ProblemsKey] as List<string> ?? [];
                return !problems.Any(p => p.Contains("may not read", StringComparison.Ordinal));
            }
            default:
                return false;
        }
    }

    /// <summary>The parts the page renderer shows this user (it passed their visible expression and permission), with the row actions it kept.</summary>
    private async Task<JsonObject> ShowsAsync(string key, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var request = Request("page", key, roles);
        var result = await world.Pipeline().RunAsync(request, ct);
        var shown = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        if (!result.Ok) return Obj(shown);
        var observer = new Observer();
        await world.Renderer().RenderAsync(result.Resolved!, request, CultureInfo.GetCultureInfo(SurfaceWorld.Culture), observer, ct);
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

    private static bool? Flag(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.True ? true : null;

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
