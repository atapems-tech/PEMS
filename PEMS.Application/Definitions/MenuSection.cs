using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// The <c>menu</c> section of a container, served as a menu definition the side menu is made of. A module writes its submenus, a model or a screen writes its
/// place.
/// <list type="bullet">
/// <item>Module: <c>{ title, icon, order, hidden, items }</c>: its own submenu (key: the module, when it has a title) and under it further subheadings and
/// links. <c>servedAs</c> names the menu definition when it is not <c>{module}-menu</c>.</item>
/// <item>Model or screen: <c>{ "in": "&lt;submenu&gt;", "order": 10 }</c>, or <c>{ "links": [ ... ] }</c> for several places. The link opens the only page of
/// the container, else its slug address; its key is the key of what it opens and its title that one's title, unless the place says otherwise.</item>
/// </list>
/// Who sees a link is never written here: it is worked out from the page (<c>permission</c> or <c>roles</c> only for what the page cannot know).
/// <see cref="Read"/> makes the menu document, <see cref="Replace"/> puts a changed one back, so an edit of the menu lands in its container. Pure (no I/O).
/// </summary>
public static class MenuSection
{
    /// <summary>The section of the container and the kind it is served as.</summary>
    public const string Name = "menu", Kind = "menu";

    private const string At = "/" + Name, Items = "/items", Links = "links";

    /// <summary>What the key of the menu definition of a container ends with.</summary>
    public const string KeySuffix = "-menu";

    /// <summary>What a link may point at: a page, a form, the slug address of a model or a screen, or a path of this site.</summary>
    public static readonly IReadOnlyList<string> Targets = ["page", "form", DefinitionSections.Model, DefinitionSections.Screen, "url"];

    /// <summary>What menus wrote in older versions; read (a customized menu keeps working), never shipped.</summary>
    public static readonly IReadOnlyList<string> Obsolete = ["titleKey", "rule", "activeControllers", "activeArea"];

    private static readonly string[] Shown = ["order", "title", "icon", "hidden", "badge"];

    /// <summary>The properties of an item of a menu.</summary>
    public static readonly IReadOnlySet<string> ItemProperties =
        new HashSet<string>(["key", "parent", "kind", "newTab", "permission", "roles", .. Shown, .. Targets, .. Obsolete], StringComparer.Ordinal);

    // the properties of a module's section that are not its own item's (linkSuffix: what the keys of page links ended with, read for a customized module)
    private static readonly HashSet<string> Around = new(StringComparer.Ordinal) { "menuTitle", "servedAs", "linkSuffix", "items" };

    /// <summary>The properties of the section of a module.</summary>
    public static readonly IReadOnlySet<string> SectionProperties = new HashSet<string>([.. Shown, .. Obsolete, .. Around], StringComparer.Ordinal);

    /// <summary>The properties of a place of a model or a screen.</summary>
    public static readonly IReadOnlySet<string> PlaceProperties = CatalogInputs.Of("menu.place").Where(n => n != Links).ToHashSet(StringComparer.Ordinal);

    /// <summary>True when a container of this kind may have a menu section.</summary>
    public static bool In(string containerKind) => containerKind is DefinitionSections.Module or DefinitionSections.Model or DefinitionSections.Screen;

    /// <summary>The key of the menu definition the section of a container is served as: <c>{module}-menu</c>, <c>{model}-model-menu</c>,
    /// <c>{screen}-screen-menu</c> (a model and a screen may have one key).</summary>
    public static string KeyOf(string kind, string container, JsonNode? section = null) => Word((section as JsonObject)?["servedAs"])
        ?? container + Suffix(kind);

    private static string Suffix(string kind) => kind == DefinitionSections.Module ? KeySuffix : "-" + kind + KeySuffix;

    /// <summary>The place of the section in its container.</summary>
    internal static string Place => At;

    /// <summary>True when <paramref name="held"/> is the menu section of a container.</summary>
    public static bool Holds(SectionedDefinition held) => held.Kind == Kind
        && (held.Pointer == At || held.Pointer.StartsWith(At + "/", StringComparison.Ordinal));

    /// <summary>
    /// The menu definition a container gives; null when it has no menu section or an empty one. An unknown property is left out here and told by
    /// <see cref="DefinitionSections.Unread"/> when an administrator saves. Its pointer is the section when the first item is the section itself, else the list
    /// its items come from.
    /// </summary>
    public static SectionedDefinition? Read(string kind, string key, JsonObject container, ICollection<DefinitionFieldError> problems)
    {
        if (!In(kind) || container[Name] is not { } node) return null;
        if (node is not JsonObject section)
            { problems.Add(new(At, "wrong-type", "Def_Err_Type", "menu is an object: the submenu of a module, or the place { in, order } of a model or a "
                + "screen.")); return null; }
        if (section.Count == 0) return null;
        // the payload is also checked without its row's key (DefinitionMembers.ContainerErrors): the container's own slug then names it
        var name = key.Length > 0 ? key : Word((container[kind] as JsonObject)?["slug"]) ?? kind;
        var module = kind == DefinitionSections.Module;
        var list = module ? "items" : Links;
        var items = new JsonArray();
        var own = module ? OwnItem(name, section) : section[Links] is null ? Placed(kind, name, container, section) : null;
        if (own is not null) items.Add((JsonNode)own);
        if (section[list] is JsonArray listed)
            for (var i = 0; i < listed.Count; i++)
            {
                if (listed[i] is not JsonObject item)
                    { problems.Add(new($"{At}/{list}/{i}", "wrong-type", "Def_Err_Type", "An entry of a menu is an object."));
                        items.Add((JsonNode)new JsonObject()); }
                else if (!module) items.Add((JsonNode)Placed(kind, name, container, item));
                // the pointers of the items after one left out are then one off (none is shipped so)
                else if (!Untitled(item)) items.Add((JsonNode)Whole(item, own is null ? null : name, section));
            }
        else if (section[list] is not null) problems.Add(new($"{At}/{list}", "wrong-type", "Def_Err_Type", $"{list} is a list."));
        return new(Kind, KeyOf(kind, name, section), new JsonObject { ["items"] = items }.ToJsonString(), (section["menuTitle"] as JsonObject)?.ToJsonString(),
            null, null, own is null ? $"{At}/{list}" : At);
    }

    /// <summary>The submenu a module is itself; null when it has no title (its items are then submenus of their own).</summary>
    private static JsonObject? OwnItem(string module, JsonObject section)
    {
        if (section["title"] is null && section["titleKey"] is null) return null;
        var own = new JsonObject { ["key"] = module, ["kind"] = "section" };
        Copy(section, own, n => SectionProperties.Contains(n) && !Around.Contains(n));
        return own;
    }

    /// <summary>An item of a module's section with the defaults of its place written out: a link under the module.</summary>
    private static JsonObject Whole(JsonObject item, string? module, JsonObject section)
    {
        var whole = new JsonObject();
        if ((item["key"]?.DeepClone() ?? KeyOfPage(item, section)) is { } key) whole["key"] = key;
        if ((item["parent"]?.DeepClone() ?? module) is { } parent) whole["parent"] = parent;
        whole["kind"] = item["kind"]?.DeepClone() ?? "link";
        Copy(item, whole, ItemProperties.Contains);
        return whole;
    }

    /// <summary>A place of a model or a screen as a link: what it opens, its key and its submenu written out.</summary>
    private static JsonObject Placed(string kind, string key, JsonObject container, JsonObject place)
    {
        var (target, opened) = Targets.FirstOrDefault(t => place[t] is not null) is { } named ? (named, Word(place[named])) : OwnTarget(kind, key, container);
        var whole = new JsonObject { ["key"] = place["key"]?.DeepClone() ?? opened, ["kind"] = "link", [target] = place[target]?.DeepClone() ?? opened };
        if (place["in"] is { } submenu) whole["parent"] = submenu.DeepClone();
        Copy(place, whole, n => n != "in" && PlaceProperties.Contains(n));
        return whole;
    }

    /// <summary>What a container opens by itself: its only page (the details page of a page it has is opened from there), else its slug address.</summary>
    private static (string Target, string? Key) OwnTarget(string kind, string key, JsonObject container)
    {
        var pages = ModelArrangements.Pages(kind, container);
        var own = pages.Where(p => !pages.Any(other => p == other + PageDetails.Suffix)).ToList();
        return own.Count == 1 ? ("page", own[0]) : (kind, key);
    }

    private static void Copy(JsonObject from, JsonObject to, Func<string, bool> takes)
    {
        foreach (var (name, value) in from)
            if (value is not null && !to.ContainsKey(name) && takes(name)) to[name] = value.DeepClone();
    }

    // an item with no title of its own and nothing to take one from is left out (the side menu would not show it)
    private static bool Untitled(JsonObject item) => item["title"] is null && item["titleKey"] is null && Targets.All(t => t == "url" || item[t] is null);

    private static JsonNode? KeyOfPage(JsonObject item, JsonObject section)
        => Word(item["page"]) is { } page ? JsonValue.Create(page + Word(section["linkSuffix"])) : null;

    /// <summary>Puts the menu document <paramref name="flat"/> back into the section of its container; the reverse of <see cref="Read"/>. Answers the problem,
    /// or null.</summary>
    public static string? Replace(string kind, SectionedDefinition held, JsonObject container, JsonObject flat)
    {
        if (container[Name] is not JsonObject section) return $"The menu '{held.Key}' is not in the {kind} any more.";
        if (flat.Select(p => p.Key).FirstOrDefault(n => n != "items") is { } other) return $"'{other}' has no place in the menu of a {kind}.";
        if (flat["items"] is not JsonArray items || items.Count == 0 || items.Any(i => i is not JsonObject))
            return "A menu has items, and every item is an object.";
        var entries = items.OfType<JsonObject>().ToList();
        var name = Word(section["servedAs"]) is null ? held.Key[..^Suffix(kind).Length] : Word((container[kind] as JsonObject)?["slug"]);
        var (next, problem) = kind == DefinitionSections.Module ? ModuleSection(name, held.Pointer == At, section, entries)
            : PlaceSection(kind, name!, container, entries);
        if (problem is null) container[Name] = next;
        return problem;
    }

    private static (JsonObject? Section, string? Problem) ModuleSection(string? module, bool titled, JsonObject section, List<JsonObject> entries)
    {
        var next = new JsonObject();
        Copy(section, next, n => n != "items" && Around.Contains(n));
        if (titled)
        {
            var own = entries[0];
            if (Word(own["key"]) != module || Word(own["kind"]) != "section")
                return (null, $"The first item of the menu is the section of its module: key '{module}', kind section.");
            if (own.Select(p => p.Key).FirstOrDefault(n => n is not ("key" or "kind")
                && (Around.Contains(n) || !SectionProperties.Contains(n))) is { } misplaced)
                return (null, $"'{misplaced}' is not a property of the section of a module.");
            Copy(own, next, n => n is not ("key" or "kind") && !Off(n, own[n]));
        }
        var list = new JsonArray();
        foreach (var item in entries.Skip(titled ? 1 : 0))
        {
            if (titled && Word(item["parent"]) is null)
                return (null, $"The item '{Word(item["key"])}' has no parent: in the menu of a module only the module's own section has none.");
            var brief = new JsonObject();
            Copy(item, brief, n => !(Off(n, item[n]) || n switch
            {
                "key" => JsonNode.DeepEquals(item[n], KeyOfPage(item, next)),
                "parent" => titled && Word(item[n]) == module,
                "kind" => Word(item[n]) == "link",
                _ => false,
            }));
            list.Add((JsonNode)brief);
        }
        if (section["items"] is JsonArray before)   // the items the menu document leaves out stay in the section
            foreach (var kept in before.OfType<JsonObject>().Where(Untitled)) list.Add(kept.DeepClone());
        next["items"] = list;
        return (next, null);
    }

    private static (JsonObject? Section, string? Problem) PlaceSection(string kind, string key, JsonObject container, List<JsonObject> entries)
    {
        var places = new JsonArray();
        foreach (var item in entries)
        {
            if (Word(item["kind"]) is not (null or "link")) return (null, $"A {kind} has links only; a submenu belongs to its module.");
            var place = new JsonObject();
            if (item["parent"] is { } submenu) place["in"] = submenu.DeepClone();
            var (target, opened) = OwnTarget(kind, key, container);
            Copy(item, place, n => n is not ("parent" or "kind") && !Off(n, item[n]) && !(n == target && Word(item[n]) == opened)
                && !(n == "key" && Targets.Any(t => t != "url" && Word(item[t]) == Word(item[n]))));
            places.Add((JsonNode)place);
        }
        return (places.Count == 1 ? (JsonObject)places[0]!.DeepClone() : new JsonObject { [Links] = places }, null);
    }

    private static bool Off(string name, JsonNode? value) => name == "hidden" && value is JsonValue v && v.TryGetValue<bool>(out var hidden) && !hidden;

    /// <summary>A pointer into the menu document as a pointer into the container: <c>/items/0/order</c> is <c>/menu/order</c> when the first item is the
    /// section itself.</summary>
    internal static string ToSection(SectionedDefinition held, string pointer)
    {
        if (!Item(pointer, out var index, out var rest)) return pointer == "/" ? At : At + pointer;
        return held.Pointer != At ? $"{held.Pointer}/{index}{rest}" : index == 0 ? At + rest : $"{At}{Items}/{index - 1}{rest}";
    }

    /// <summary>The reverse of <see cref="ToSection"/>: the menu's title and the like have no place of their own in the document.</summary>
    internal static string ToItems(SectionedDefinition held, string place)
    {
        if (held.Pointer != At) return place.StartsWith(held.Pointer, StringComparison.Ordinal) ? Items + place[held.Pointer.Length..] : "";
        var inner = place[At.Length..];
        if (Item(inner, out var index, out var rest)) return $"{Items}/{index + 1}{rest}";
        if (inner.Length == 0 || inner == Items) return inner;
        return Around.Contains(inner[1..].Split('/')[0]) ? "" : Items + "/0" + inner;
    }

    private static bool Item(string pointer, out int index, out string rest)
    {
        (index, rest) = (-1, "");
        if (!pointer.StartsWith(Items + "/", StringComparison.Ordinal)) return false;
        var tail = pointer[(Items.Length + 1)..];
        var slash = tail.IndexOf('/');
        rest = slash < 0 ? "" : tail[slash..];
        return int.TryParse(slash < 0 ? tail : tail[..slash], out index) && index >= 0;
    }
}
