using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1250 (N1): the <c>menu</c> section of a module container, served as the menu definition <c>{module}-menu</c> the sidebar sync reads. The section writes only what its module and
/// its pages cannot say: <c>{ rule, order, title, icon, hidden, menuTitle, linkSuffix, items }</c>. <see cref="Read"/> makes the menu document of it: first the module's own section item
/// (its key is the module), then every item, whose defaults are: parent = the module, kind = link, rule = the section's rule, key = the page's key plus <c>linkSuffix</c>. A link to a page
/// may leave out its title: it takes the page's (the sidebar sync reads it). <see cref="Replace"/> is the reverse, so an edit of the menu definition lands in its module. Pure (no I/O).
/// </summary>
public static class MenuSection
{
    /// <summary>The section of the module container and the kind it is served as.</summary>
    public const string Name = "menu", Kind = "menu";

    private const string At = "/" + Name, Items = "/items";

    /// <summary>What the key of the menu definition of a module ends with.</summary>
    public const string KeySuffix = "-menu";

    /// <summary>The properties of the section that are not its own item's: the title of the menu definition, what every page link's key ends with, and the items.</summary>
    private static readonly HashSet<string> Around = new(StringComparer.Ordinal) { "menuTitle", "linkSuffix", "items" };

    /// <summary>The properties of an item of the section (the module's own item has all but the ones its place gives: key, parent, kind and the targets).</summary>
    public static readonly IReadOnlySet<string> ItemProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        "key", "parent", "kind", "order", "titleKey", "title", "icon", "rule", "page", "form", "url", "newTab", "badge", "activeControllers", "activeArea", "hidden",
    };

    private static readonly HashSet<string> Placed = new(StringComparer.Ordinal) { "key", "parent", "kind", "page", "form", "url", "newTab" };

    /// <summary>The properties of the section itself.</summary>
    public static readonly IReadOnlySet<string> SectionProperties = new HashSet<string>(ItemProperties.Except(Placed).Concat(Around), StringComparer.Ordinal);

    /// <summary>The key of the menu definition a module's section is served as.</summary>
    public static string KeyOf(string module) => module + KeySuffix;

    /// <summary>True when <paramref name="held"/> is the menu of a module container.</summary>
    public static bool Holds(SectionedDefinition held) => held.Kind == Kind && held.Pointer == At;

    /// <summary>
    /// The menu definition the module container <paramref name="module"/> gives; null when it has no menu section or an empty one. An unknown property is left out here and told by
    /// <see cref="DefinitionSections.Unread"/> when an administrator saves.
    /// </summary>
    public static SectionedDefinition? Read(string module, JsonObject container, ICollection<DefinitionFieldError> problems)
    {
        if (container[Name] is not { } node) return null;
        if (node is not JsonObject section) { problems.Add(new(At, "wrong-type", "Def_Err_Type", "menu is an object { rule, order, title, icon, menuTitle, hidden, linkSuffix, items }.")); return null; }
        if (section.Count == 0) return null;
        // the payload is also checked without its row's key (DefinitionMembers.ContainerErrors): the module's own slug then names it
        var slug = module.Length > 0 ? module : Str((container[DefinitionSections.Module] as JsonObject)?["slug"]) ?? DefinitionSections.Module;
        var own = new JsonObject { ["key"] = slug, ["kind"] = "section" };
        foreach (var (name, value) in section)
            if (SectionProperties.Contains(name) && !Around.Contains(name) && value is not null) own[name] = value.DeepClone();
        var items = new JsonArray { (JsonNode)own };
        if (section["items"] is JsonArray listed)
            for (var i = 0; i < listed.Count; i++)
            {
                if (listed[i] is not JsonObject item) { problems.Add(new($"{At}{Items}/{i}", "wrong-type", "Def_Err_Type", "An item is an object.")); items.Add((JsonNode)new JsonObject()); continue; }
                // an item with no title of its own and no page to take one from is left out, as the menus written in code did (the sidebar would not show it); the pointers
                // of the items after it are then one off (none is shipped so)
                if (LeftOut(item)) continue;
                items.Add((JsonNode)Whole(item, slug, section));
            }
        else if (section["items"] is not null) problems.Add(new(At + Items, "wrong-type", "Def_Err_Type", "items is a list."));
        return new(Kind, KeyOf(slug), new JsonObject { ["items"] = items }.ToJsonString(), (section["menuTitle"] as JsonObject)?.ToJsonString(), null, null, At);
    }

    /// <summary>An item of the section with the defaults of its place written out.</summary>
    private static JsonObject Whole(JsonObject item, string module, JsonObject section)
    {
        var whole = new JsonObject();
        if ((item["key"]?.DeepClone() ?? KeyOfPage(item, section)) is { } key) whole["key"] = key;
        whole["parent"] = item["parent"]?.DeepClone() ?? module;
        whole["kind"] = item["kind"]?.DeepClone() ?? "link";
        if ((item["rule"] ?? section["rule"])?.DeepClone() is { } rule) whole["rule"] = rule;
        foreach (var (name, value) in item)
            if (ItemProperties.Contains(name) && !whole.ContainsKey(name) && value is not null) whole[name] = value.DeepClone();
        return whole;
    }

    private static bool LeftOut(JsonObject item) => item["title"] is null && item["titleKey"] is null && item["page"] is null;

    private static JsonNode? KeyOfPage(JsonObject item, JsonObject section)
        => Str(item["page"]) is { } page ? JsonValue.Create(page + Str(section["linkSuffix"])) : null;

    /// <summary>Puts the menu document <paramref name="flat"/> back into the section of the module container; the reverse of <see cref="Read"/>. Answers the problem, or null.</summary>
    public static string? Replace(SectionedDefinition held, JsonObject container, JsonObject flat)
    {
        if (container[Name] is not JsonObject section) return $"The menu '{held.Key}' is not in the module any more.";
        var module = held.Key[..^KeySuffix.Length];
        if (flat.Select(p => p.Key).FirstOrDefault(n => n != "items") is { } other) return $"'{other}' has no place in the menu of a module.";
        if (flat["items"] is not JsonArray items || items.Count == 0 || items[0] is not JsonObject own || Str(own["key"]) != module || Str(own["kind"]) != "section")
            return $"The first item of '{held.Key}' is the section of its module: key '{module}', kind section.";
        if (own.Select(p => p.Key).FirstOrDefault(n => n is not ("key" or "kind") && (Around.Contains(n) || !SectionProperties.Contains(n))) is { } misplaced)
            return $"'{misplaced}' is not a property of the section of a module.";
        var next = new JsonObject();
        foreach (var name in section.Select(p => p.Key).Where(Around.Contains))
            if (name != "items") next[name] = section[name]?.DeepClone();
        foreach (var (name, value) in own)
            if (name is not ("key" or "kind") && !Default(name, value)) next[name] = value?.DeepClone();
        var list = new JsonArray();
        foreach (var node in items.Skip(1))
        {
            if (node is not JsonObject item) return "An item of a menu is an object.";
            if (Str(item["parent"]) is null) return $"The item '{Str(item["key"])}' has no parent: in the menu of a module only the module's own section has none.";
            var brief = new JsonObject();
            foreach (var (name, value) in item)
            {
                var given = name switch
                {
                    "key" => JsonNode.DeepEquals(value, KeyOfPage(item, next)),
                    "parent" => Str(value) == module,
                    "kind" => Str(value) == "link",
                    "rule" => JsonNode.DeepEquals(value, next["rule"]),
                    _ => Default(name, value),
                };
                if (!given) brief[name] = value?.DeepClone();
            }
            list.Add((JsonNode)brief);
        }
        // the items the menu document leaves out (LeftOut) stay in the section
        if (section["items"] is JsonArray before)
            foreach (var kept in before.OfType<JsonObject>().Where(LeftOut)) list.Add(kept.DeepClone());
        next["items"] = list;
        container[Name] = next;
        return null;
    }

    private static bool Default(string name, JsonNode? value) => value is null || (name == "hidden" && value is JsonValue v && v.TryGetValue<bool>(out var hidden) && !hidden);

    /// <summary>A pointer into the menu document as a pointer into the section: <c>/items/0/rule</c> is <c>/rule</c>, <c>/items/3/page</c> is <c>/items/2/page</c>.</summary>
    internal static string ToSection(string pointer)
    {
        if (!Item(pointer, out var index, out var rest)) return pointer == "/" ? "" : pointer;
        return index == 0 ? rest : $"{Items}/{index - 1}{rest}";
    }

    /// <summary>The reverse of <see cref="ToSection"/>.</summary>
    internal static string ToItems(string place)
    {
        if (Item(place, out var index, out var rest)) return $"{Items}/{index + 1}{rest}";
        if (place.Length == 0 || place == Items) return place;
        return Around.Contains(place[1..].Split('/')[0]) ? "" : Items + "/0" + place;   // the menu's title and the links' key ending have no place of their own in the document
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

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
}
