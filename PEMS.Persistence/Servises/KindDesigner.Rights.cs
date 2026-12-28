using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>
/// SCRUM-81: who may do what with the parts of a module, on the module page. Every right its models, flows and screens have is a row with the roles the
/// module gives it to; a right with no role is nobody's, so a new module is closed. A right is given in the draft of the module (a permission set of its
/// <c>permissions</c> section), and counts once that is published.
/// </summary>
public sealed partial class KindDesigner
{
    private const string PermissionSection = "permissions", Grants = "grants";

    private static readonly (string Verb, string En, string Fa)[] ModelVerbs =
        [("read", "See the rows", "دیدن ردیف‌ها"), ("write", "Add and change rows", "افزودن و تغییر ردیف‌ها"), ("delete", "Delete rows", "حذف ردیف‌ها")];

    private static readonly Dictionary<string, (string En, string Fa)> OwnVerbs = new(StringComparer.Ordinal) { ["create"] = ("Add rows", "افزودن ردیف"),
        ["edit"] = ("Change rows", "تغییر ردیف‌ها") };

    public async Task<List<RightRow>> ModuleRightsAsync(string module, string? permission = null, string? culture = null)
    {
        if (Clean(module) is not { } m || await ReadAsync(Stored(m)) is not { Current: { } root }) return [];
        var given = Sets(GrantShapes.Whole(root)).SelectMany(GrantsOf).ToLookup(g => Str(g["permission"]) ?? "", g => Join(g["roles"]));
        var rows = new List<RightRow>();
        void Add(string key, string owner, string verb, string text)
        {
            var right = $"{key}.{verb}";
            if (rows.All(r => r.Permission != right))
                rows.Add(new RightRow(m, right, owner, text, string.Join(", ", given[right].SelectMany(r => r.Split(", ")).Distinct(StringComparer.Ordinal))));
        }
        string Text((string En, string Fa) label) => culture?.StartsWith("fa", StringComparison.OrdinalIgnoreCase) == true ? label.Fa : label.En;
        bool Asked(string key) => Clean(permission) is not { } only || only.StartsWith(key + ".", StringComparison.Ordinal);

        foreach (var model in (await AllAsync(SlugKinds.Model)).Where(d => InModule(SlugKinds.Model, d.Key, m) && Asked(d.Key)))
        {
            var owner = Label(model.Key, ParseOrNull(model.TitleJson), culture);
            foreach (var (verb, en, fa) in ModelVerbs) Add(model.Key, owner, verb, Text((en, fa)));
            var (_, document, _) = await ReadAsync($"core:{SlugKinds.Model}:{model.Key}");
            foreach (var verb in (document?["rights"] as JsonArray ?? []).Select(Str).OfType<string>().Where(OwnVerbs.ContainsKey))
                Add(model.Key, owner, verb, Text(OwnVerbs[verb]));
            var (_, flow, _) = await ReadAsync($"core:{SlugKinds.Workflow}:{model.Key}");
            foreach (var step in (flow?["transitions"] as JsonArray ?? []).OfType<JsonObject>())
                if (Str(step["slug"]) is { } slug) Add(model.Key, owner, slug, Label(slug, step["title"], culture));
        }
        foreach (var screen in (await AllAsync(SlugKinds.Screen)).Where(d => d.Key.Split('.') is [var own, _] && own == m && Asked(d.Key)))
            Add(screen.Key, Label(screen.Key, ParseOrNull(screen.TitleJson), culture), "read", Text(("Open the page", "باز کردن صفحه")));
        return rows.Where(r => Clean(permission) is not { } only || r.Permission == only).ToList();
    }

    public async Task<(bool Success, string? Error)> SaveRightAsync(string module, string permission, string? roles, string actor)
    {
        if (Clean(module) is not { } m || Clean(permission) is not { } right || (await ModuleRightsAsync(m, right)).Count == 0)
            return (false, $"The module has no right '{permission}'.");
        return await EditAsync(Stored(m), actor, "Designer: right " + right, root => InSections(m, root) ?? SetGrant(m, root, right, roles));
    }

    private static string Stored(string module) => $"core:{SlugKinds.Module}:{module}{ServedDefinitions.StoredMark}";

    private static bool InModule(string kind, string key, string module) => Slug.TryParseKey(kind, key, out var m, out _, out _) && m == module;

    private static IEnumerable<JsonObject> Sets(JsonObject root) => (root[PermissionSection] as JsonObject ?? new JsonObject())
        .Select(s => s.Value?["payload"]).OfType<JsonObject>();

    private static IEnumerable<JsonObject> GrantsOf(JsonObject set) => (set[Grants] as JsonArray ?? []).OfType<JsonObject>();

    /// <summary>A module that still is its settings alone becomes a module with sections, with the same settings, so it has a place for its rights.</summary>
    private static string? InSections(string module, JsonObject root)
    {
        if (DefinitionSections.IsSectioned(SlugKinds.Module, root)) return null;
        var settings = (JsonObject)root.DeepClone();
        root.Clear();
        root[SlugKinds.Module] = new JsonObject { ["slug"] = module };
        return DefinitionSections.Replace(SlugKinds.Module, root, NoHead(module), settings);
    }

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
            var set = Sets(root).FirstOrDefault(s => Str(s["module"]) == name && s[Grants] is JsonArray) ?? NewSet(module, name, root);
            ((JsonArray)set[Grants]!).Add(grant = new JsonObject { ["permission"] = permission });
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
            ["version"] = 1, ["title"] = new JsonObject { ["en"] = "Who may do what", ["fa"] = "چه کسی چه کاری می‌تواند بکند" }, ["payload"] = payload,
        };
        return payload;
    }
}
