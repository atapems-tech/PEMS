using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// What a reader is offered: a part, a button or a link that names a right is shown to who has it, one that names none to who may use the form or the action it
// opens. The server decides again when the form opens and when the action runs.
public sealed partial class PageRenderer
{
    /// <summary>What an address leads to, with the values it brings along.</summary>
    private sealed record Target(string Kind, string Key, IReadOnlyDictionary<string, string> Values);

    /// <summary>Without the access service (tests, a host without it) a part or action that names a right is left out. The question is asked of the definition
    /// the part leads to (<see cref="TargetAsync"/>), with the same kind and key as the host asks it, so the grants of that definition (allow or deny) count for
    /// the button as they count for the page, the form or the action.</summary>
    private readonly Dictionary<string, bool> _granted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _letsIn = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Target?> _targets = new(StringComparer.Ordinal);

    [GeneratedRegex(@"\{\{[^}]*\}\}|\{[^}]*\}")]
    private static partial Regex Placeholder();

    private static string ReaderOf(PageRender render) => string.Join(",", render.Request.Roles.Order(StringComparer.Ordinal));

    private async Task<bool> GrantedAsync(string permission, string? address, PageRender render)
    {
        if (access is null) return false;
        var roles = render.Request.Roles;
        var target = await TargetAsync(address, render);
        var key = ReaderOf(render) + "|" + permission + "|" + target?.Kind + "|" + target?.Key;
        if (!_granted.TryGetValue(key, out var granted))
            _granted[key] = granted = target is { } t ? await access.CanOpenAsync(t.Kind, t.Key, permission, roles, render.Ct)
                : await access.CanOpenAsync(permission, roles, render.Ct);
        return granted;
    }

    private async Task<bool> MayAsync(JsonNode? node, JsonObject options, PageRender render)
        => Str(node) is { } permission && !string.IsNullOrWhiteSpace(permission) ? await GrantedAsync(permission, AddressOf(options), render)
            : await LetsInAsync(AddressOf(options), render);

    /// <summary>The address a part leads to: its <c>href</c>, else its <c>url</c>, else the form of its choice of rows.</summary>
    private static string? AddressOf(JsonObject options) => Str(options["href"]) ?? Str(options["url"]) ?? Str(options["formUrl"]);

    /// <summary><c>/a/{key}</c> is an action, <c>/f/{key}</c> a form, <c>/p/{key}</c> a page, a slug address the definition it maps to
    /// (<see cref="ModelAddresses"/>); null for any other address.</summary>
    private async Task<Target?> TargetAsync(string? address, PageRender render)
    {
        if (string.IsNullOrWhiteSpace(address) || address[0] != '/' || address.StartsWith("//", StringComparison.Ordinal)) return null;
        if (_targets.TryGetValue(address, out var known)) return known;
        var (appKey, ct) = (render.Request.AppKey, render.Ct);
        var path = Placeholder().Replace(address, "1").Split('#')[0].Split('?', 2);
        var query = path.Length == 2 ? "?" + path[1] : null;
        var target = Host(path[0] + query);
        if (target is null && ModelAddresses.Segments(path[0]) is { } segments
            && await ModelAddresses.RewriteAsync(segments,
                async k => await store.GetPublishedAsync(SlugKinds.Model, k, appKey, ct) is not null,
                async k => await store.GetPublishedAsync(SlugKinds.Screen, k, appKey, ct) is { } s ? (true, ModelAddresses.IsForm(s.PayloadJson))
                    : (false, false), query) is { } host)
            target = Host(host);
        return _targets[address] = target;

        static Target? Host(string whole)
        {
            var at = whole.Split('?', 2);
            var parts = at[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
            var kind = parts.FirstOrDefault() switch { "a" => "action", "f" => "form", "p" => "page", _ => null };
            if (kind is null || parts.Length < 2) return null;
            var asked = System.Web.HttpUtility.ParseQueryString(at.Length == 2 ? at[1] : "");
            var values = asked.AllKeys.OfType<string>().ToDictionary(n => n, n => asked[n] ?? "", StringComparer.Ordinal);
            if (parts.Length > 2) values["id"] = parts[2];
            return new(kind, parts[1], values);
        }
    }

    /// <summary>Whether the form or the action an address leads to lets the reader in by their rights. It is asked once for an address, never for a row: what a
    /// row decides is left to the run. A page is not asked.</summary>
    private async Task<bool> LetsInAsync(string? address, PageRender render)
    {
        if (actionExecutor is null || access is null || await TargetAsync(address, render) is not { Kind: not "page" } target) return true;
        var key = ReaderOf(render) + "|" + render.Request.UserName + "|" + address;
        if (!_letsIn.TryGetValue(key, out var may))
            _letsIn[key] = may = target.Kind == "form" ? await OpensAsync(target, render) : await RunsAsync(target.Key, target, render);
        return may;
    }

    // a form nobody may save is no use: one of its actions has to let the reader in too
    private async Task<bool> OpensAsync(Target form, PageRender render)
    {
        var (status, payload) = await new DefinitionPipeline(store, access!, []).OpenedAsync(
            render.Request with { Kind = form.Kind, Key = form.Key, Parameters = form.Values }, render.Ct);
        if (status != PipelineStatus.Ok) return status != PipelineStatus.Forbidden;
        var saves = Objects(payload?["submitActions"]).Select(a => Str(a["actionKey"])).Append(Str(payload?["actionKey"])).OfType<string>().ToList();
        foreach (var action in saves)
            if (await RunsAsync(action, form, render)) return true;
        return saves.Count == 0;
    }

    private async Task<bool> RunsAsync(string action, Target target, PageRender render)
        => await actionExecutor!.AccessAsync(action, new ActionInvocation(target.Values.ToDictionary(v => v.Key, v => (string?)v.Value), render.Request.Culture,
            render.Request.Roles, render.Request.UserName) { Offered = true }, render.Request.AppKey, render.Ct) is not (ActionAccess.Forbidden or ActionAccess.Denied);

    /// <summary>The lists of a part that hold its buttons and links.</summary>
    private static readonly HashSet<string> Buttons = new(StringComparer.Ordinal) { "actions", "blocks", "bulkActions", "items", "keys", "links", "more" };

    private static List<JsonArray> Filled(JsonObject options)
        => new[] { options["blocks"], options["items"] }.OfType<JsonArray>().Where(list => list.Count > 0).ToList();

    /// <summary>Leaves out every button and link the reader may not use, at any depth; false when a part that is only a list of them has none left.</summary>
    private async Task<bool> KeepPermittedAsync(JsonObject options, PageRender render)
    {
        var filled = Filled(options);
        await KeepIn(options);
        return filled.All(list => list.Count > 0);

        async Task KeepIn(JsonObject node)
        {
            foreach (var (name, value) in node.ToList())
            {
                if (value is JsonObject inner) await KeepIn(inner);
                foreach (var entry in Objects(value).ToList())
                    if (Buttons.Contains(name) && !await MayAsync(entry["permission"], entry, render)) ((JsonArray)value!).Remove(entry);
                    else await KeepIn(entry);
            }
        }
    }

    /// <summary>An option named <c>...Url</c> (newUrl, saveUrl, deleteUrl, moveUrl, uploadUrl, actionUrl) that leads to a form or an action the reader may not
    /// use is left out, so the component shows its read-only form (a preview without a pin save, a board without moves) instead of offering a post the server
    /// refuses.</summary>
    private async Task KeepUsableAddressesAsync(JsonObject options, PageRender render)
    {
        foreach (var (name, value) in options.ToList())
            if (name.Length > 3 && name.EndsWith("Url", StringComparison.Ordinal) && !await LetsInAsync(Str(value), render)) options.Remove(name);
    }
}
