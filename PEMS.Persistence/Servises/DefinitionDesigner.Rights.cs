using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>Who may do what with the parts of a module, on the module page. Every right that decides something is a row with the roles the module gives it to:
/// first the ones the module names itself (<c>Permit.View</c>), then those of its models, flows and screens. A model that names its rights has no others, and a
/// verb open to everyone says so. A right with no role is nobody's, so a new module is closed. A right is given in the draft of the module (a permission set
/// of its <c>permissions</c> section), and counts once that is published.</summary>
public sealed partial class DefinitionDesigner
{
    private const string PermissionSection = "permissions", Grants = "grants";

    /// <summary>The rights every model has, and the ones a model may add; <c>designer.right.*</c> says what each allows.</summary>
    public static readonly IReadOnlyList<string> ModelVerbs = ["read", "write", "delete"], OwnVerbs = ["create", "edit"];

    public async Task<List<RightRow>> ModuleRightsAsync(string module, string? permission = null, string? culture = null, string? model = null)
    {
        if (Clean(module) is not { } m || await ReadAsync(Stored(m)) is not { Found: { } found, Current: { } root }) return [];
        var sets = Sets(GrantShapes.Whole(root)).ToList();
        var given = sets.SelectMany(GrantsOf).ToLookup(g => Str(g["permission"]) ?? "", g => Join(g["roles"]));
        var rows = new List<RightRow>();
        void AddRight(string right, string owner, string text)
        {
            if (rows.All(r => r.Permission != right))
                rows.Add(new RightRow(m, right, owner, text, string.Join(", ", given[right].SelectMany(r => r.Split(", ")).Distinct(StringComparer.Ordinal))));
        }
        void Add(string key, string owner, string verb, string text) => AddRight($"{key}.{verb}", owner, text);
        string Words(string text, params object?[] values) => Say(DefinitionChanges.IsPersian(culture), "designer.right." + text, values);
        string Text(string verb, IReadOnlyCollection<string>? open = null) => open is null || !(verb == "write" ? OwnVerbs.All(open.Contains) : open.Contains(verb))
            ? Words(verb) : Words("everyone", Words(verb));
        bool Asked(string key) => Clean(permission) is not { } only || only.StartsWith(key + ".", StringComparison.Ordinal);

        var name = Label(m, ParseOrNull(found.TitleJson), culture);
        foreach (var set in sets)
        {
            foreach (var declared in Items(set, "permissions"))
                if (Str(declared["name"]) is { } right) AddRight(right, name, Label(right, declared["title"], culture));
            foreach (var right in GrantsOf(set).Select(g => Str(g["permission"])).OfType<string>().Where(r => r.Split('.').Length == 2)) AddRight(right, name, right);
        }
        foreach (var owned in (await AllAsync(SlugKinds.Model)).Where(d => InModule(SlugKinds.Model, d.Key, m) && Asked(d.Key)))
        {
            var (_, document, _) = await ReadAsync($"core:{SlugKinds.Model}:{owned.Key}");
            if (document?["permissions"] is JsonObject) continue;   // the rights it names decide, for its steps too
            var owner = Label(owned.Key, ParseOrNull(owned.TitleJson), culture);
            var open = (document?["everyone"] as JsonArray ?? []).Select(Str).OfType<string>().ToList();
            foreach (var verb in ModelVerbs) Add(owned.Key, owner, verb, Text(verb, open));
            foreach (var verb in (document?["rights"] as JsonArray ?? []).Select(Str).OfType<string>().Where(OwnVerbs.Contains))
                Add(owned.Key, owner, verb, Text(verb, open));
            var (_, flow, _) = await ReadAsync($"core:{SlugKinds.Flow}:{owned.Key}");
            foreach (var step in Items(flow, "transitions"))
                if (Str(step["slug"]) is { } slug) Add(owned.Key, owner, slug, Label(slug, step["title"], culture));
        }
        foreach (var screen in (await AllAsync(SlugKinds.Screen)).Where(d => d.Key.Split('.') is [var own, _] && own == m && Asked(d.Key)))
            Add(screen.Key, Label(screen.Key, ParseOrNull(screen.TitleJson), culture), "read", Text("open"));
        return rows.Where(r => (Clean(permission) is not { } only || r.Permission == only)
            && (Clean(model) is not { } of || r.Permission.StartsWith(of + ".", StringComparison.Ordinal))).ToList();
    }

    public async Task<List<SlugOption>> RightOptionsAsync(string reference, string? culture = null)
        => (await ModuleRightsAsync(KeyIn(reference).Split('.')[0], culture: culture)).Select(r => new SlugOption(r.Permission, $"{r.Part}: {r.Right}"))
            .Concat((menu is null ? [] : await menu.GetViewPermissionNamesAsync()).Select(p => new SlugOption(p, p))).DistinctBy(o => o.Value).ToList();

    public async Task<(bool Success, string? Error)> SaveRightAsync(string module, string permission, string? roles, string actor)
    {
        if (Clean(module) is not { } m || Clean(permission) is not { } right || (await ModuleRightsAsync(m, right)).Count == 0)
            return (false, Say("designer.moduleHasNoRight", permission));
        return await EditAsync(Stored(m), actor, "Designer: right " + right, root => SetGrant(m, root, right, roles));
    }

    // whether the module gives the right to a role
    private async Task<bool> IsGrantedAsync(string permission) => (await ReadAsync(Stored(Address(permission).Module))).Current is { } root
        && Sets(GrantShapes.Whole(root)).SelectMany(GrantsOf).Any(g => Str(g["permission"]) == permission);

    private static string Stored(string module) => $"core:{SlugKinds.Module}:{module}{ServedDefinitions.StoredMark}";

    private static bool InModule(string kind, string key, string module) => Slug.TryParseKey(kind, key, out var m, out _, out _) && m == module;

    private static IEnumerable<JsonObject> Sets(JsonObject root) => (root[PermissionSection] as JsonObject ?? new JsonObject())
        .Select(s => s.Value?["payload"]).OfType<JsonObject>();

    private static IEnumerable<JsonObject> GrantsOf(JsonObject set) => Items(set, Grants);

    /// <summary>The roles of a right: written where the module gives it already, else in its first set of model rights, else in a new set; no role takes
    /// the right out of the module.</summary>
    private static string? SetGrant(string module, JsonObject root, string permission, string? roles)
    {
        GrantShapes.WriteOut(root);   // a right is changed on its own
        var name = Slug.PascalName(module);
        var grant = Sets(root).SelectMany(GrantsOf).FirstOrDefault(g => Str(g["permission"]) == permission);
        foreach (var other in Sets(root).SelectMany(GrantsOf).Where(g => g != grant && Str(g["permission"]) == permission).ToList())
            (other.Parent as JsonArray)?.Remove(other);
        if (grant is null)
        {
            var set = Sets(root).FirstOrDefault(s => Items(s, "permissions").Any(p => Str(p["name"]) == permission))
                ?? Sets(root).FirstOrDefault(s => Str(s["module"]) == name && s[Grants] is JsonArray) ?? NewSet(module, name, root);
            if (set[Grants] is not JsonArray grants) set[Grants] = grants = [];
            grants.Add(grant = new JsonObject { ["permission"] = permission });
        }
        if (SetRoles(grant, "roles", roles) is { } bad) return bad;
        if (grant["roles"] is null) (grant.Parent as JsonArray)?.Remove(grant);
        var sets = root[PermissionSection] as JsonObject ?? new JsonObject();
        foreach (var empty in sets.Where(s => s.Value?["payload"] is JsonObject { Count: 2 } p && p[Grants] is JsonArray { Count: 0 }).Select(s => s.Key)
            .ToList()) sets.Remove(empty);
        if (sets.Count == 0) root.Remove(PermissionSection);
        return null;
    }

    private static JsonObject NewSet(string module, string name, JsonObject root)
    {
        var payload = new JsonObject { ["module"] = name, [Grants] = new JsonArray() };
        if (root[PermissionSection] is not JsonObject sets) root[PermissionSection] = sets = new JsonObject();
        sets[module + "-rights"] = new JsonObject
        {
            ["version"] = 1, ["title"] = Shipped("designer.rightsTitle"), ["payload"] = payload,
        };
        return payload;
    }
}
