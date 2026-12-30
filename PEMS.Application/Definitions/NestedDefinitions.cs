using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The place of a whole definition inside another one: the section, and the kind and key of the inner one.</summary>
public sealed record Nest(string Section, string Kind, string Key)
{
    /// <summary>Its entry in the section, and its own sections in that entry.</summary>
    public string Entry => DefinitionSections.PlaceOf(Section, Key);

    public string At => Entry + "/payload";
}

/// <summary>A definition may hold whole other definitions: a model its workflows, a module its screens. Each stands in an entry <c>{ title, description,
/// payload }</c> with the sections of its own kind and is read, changed and upgraded as if it were stored alone; its kind and key stay what they were.</summary>
public static class NestedDefinitions
{
    private static readonly IReadOnlyDictionary<string, (string Section, string Kind)> Sections =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            [DefinitionSections.Model] = ("workflows", DefinitionSections.Flow), [DefinitionSections.Module] = ("screens", DefinitionSections.Screen),
        };

    /// <summary>The definition that holds (<paramref name="kind"/>, <paramref name="key"/>) by its name: the model of a workflow, the module of a screen; null
    /// for a kind nothing holds.</summary>
    public static (string Kind, string Key)? HomeOf(string kind, string key) => kind switch
    {
        DefinitionSections.Flow => (DefinitionSections.Model, key),
        DefinitionSections.Screen => (DefinitionSections.Module, key.Split('.')[0]),
        _ => null,
    };

    public static bool IsSection(string kind, string name) => Sections.TryGetValue(kind, out var own) && own.Section == name;

    /// <summary>The kind of the definitions one of this kind holds; null when it holds none.</summary>
    public static string? KindIn(string kind) => Sections.TryGetValue(kind, out var own) ? own.Kind : null;

    /// <summary>The payload without the definitions it holds; itself when it holds none.</summary>
    public static JsonObject Without(string kind, JsonObject payload) => Sections.TryGetValue(kind, out var own) && payload.ContainsKey(own.Section)
        ? new JsonObject(payload.Where(p => p.Key != own.Section).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))) : payload;

    /// <summary>The entries of a payload, by their place; what is no entry is told in <paramref name="problems"/>.</summary>
    public static IReadOnlyList<(Nest Nest, JsonObject Entry, JsonObject Payload)> In(string kind, JsonObject payload,
        ICollection<DefinitionFieldError>? problems = null)
    {
        if (!Sections.TryGetValue(kind, out var own) || payload[own.Section] is not { } section) return [];
        var found = new List<(Nest, JsonObject, JsonObject)>();
        if (section is not JsonObject entries) problems?.Add(Wrong("/" + own.Section, $"{own.Section} maps a key to {{ title, description, payload }}."));
        foreach (var (key, value) in section as JsonObject ?? [])
        {
            var nest = new Nest(own.Section, own.Kind, key);
            if (value is JsonObject entry && entry["payload"] is JsonObject inner && entry["title"] is JsonObject) found.Add((nest, entry, inner));
            else problems?.Add(Wrong(nest.Entry, $"A {own.Kind} here is {{ title, description, payload }}, the title in fa and en."));
        }
        return found;
    }

    /// <summary>The inner definitions that give no head in <paramref name="parts"/>, each as a whole (<see cref="SectionedDefinition.Whole"/>).</summary>
    public static IEnumerable<SectionedDefinition> WithoutHead(string kind, JsonObject payload, IReadOnlyCollection<SectionedDefinition> parts)
        => In(kind, payload).Where(n => !parts.Any(p => p.Own && p.Nest == n.Nest))
            .Select(n => new SectionedDefinition(n.Nest.Kind, n.Nest.Key, SharedPieces.Shown(n.Payload).ToJsonString(), null, null, null, "") { Whole = true }
                .In(n.Nest, n.Entry));

    /// <summary>The inner definitions that differ between two payloads of one row: changed, added or taken out.</summary>
    public static IReadOnlyList<(string Kind, string Key)> Changed(string kind, string? fromJson, string toJson)
    {
        Dictionary<Nest, JsonObject> Entries(string? json) => ServedDefinitions.Parse(json) is { } payload
            ? In(kind, payload).ToDictionary(n => n.Nest, n => n.Entry) : [];
        var (before, after) = (Entries(fromJson), Entries(toJson));
        return before.Keys.Union(after.Keys).Where(n => !JsonNode.DeepEquals(before.GetValueOrDefault(n), after.GetValueOrDefault(n)))
            .Select(n => (n.Kind, n.Key)).ToList();
    }

    /// <summary>The entry of <paramref name="nest"/> in a payload; made (empty) when there is none and <paramref name="make"/> is set.</summary>
    public static JsonObject? EntryIn(JsonObject payload, Nest nest, bool make = false)
    {
        if (payload[nest.Section]?[nest.Key] is JsonObject entry || !make) return payload[nest.Section]?[nest.Key] as JsonObject;
        if (payload[nest.Section] is not JsonObject entries) payload[nest.Section] = entries = new JsonObject();
        entries[nest.Key] = entry = new JsonObject();
        return entry;
    }

    public static JsonObject? PayloadIn(JsonObject payload, Nest nest) => EntryIn(payload, nest)?["payload"] as JsonObject;

    /// <summary>The payload a new definition of a kind inside another one begins with.</summary>
    public static JsonObject New(string kind, string slug)
    {
        var head = new JsonObject { ["slug"] = slug };
        var payload = new JsonObject { [kind] = head };
        if (kind == DefinitionSections.Screen) head["page"] = new JsonObject { ["layout"] = "dashboard-page" };   // the usual one; another can be chosen
        if (kind == DefinitionSections.Flow) (payload["statuses"], payload["transitions"]) = (new JsonArray(), new JsonArray());
        return payload;
    }

    /// <summary>The key a new entry gets by the name typed for it, or by its English title when the name has no Latin letter: under the module of
    /// <paramref name="holderKey"/> when it says none; null when neither gives one.</summary>
    public static string? KeyOf(string holderKey, string name, string? title)
    {
        if (name.Contains('.')) return name;
        var slug = Slug.FromName(name) is { Length: > 0 } own ? own : Slug.FromName(title);
        return slug.Length == 0 ? null : $"{holderKey.Split('.')[0]}.{slug}";
    }

    /// <summary>Gives each entry without a payload the one it begins with, so it can be opened at once.</summary>
    public static void Begin(string kind, JsonObject payload)
    {
        if (!Sections.TryGetValue(kind, out var own) || payload[own.Section] is not JsonObject entries) return;
        foreach (var (key, value) in entries)
        {
            if (value is not JsonObject entry || entry["payload"] is not null) continue;
            var begun = New(own.Kind, key[(key.IndexOf('.') + 1)..]);
            if (begun[DefinitionSections.Screen]?["page"] is JsonObject page) page["permission"] = key + ".read";   // its own right, which the module gives to roles
            entry["payload"] = begun;
        }
    }

    /// <summary>Takes the entry out, and the section with its last one.</summary>
    public static void Remove(JsonObject payload, Nest nest)
    {
        if (payload[nest.Section] is JsonObject entries && entries.Remove(nest.Key) && entries.Count == 0) payload.Remove(nest.Section);
    }

    /// <summary>A workflow with the model it stands in, when it does not name one itself.</summary>
    public static JsonObject Named(string holderKey, JsonObject holder, Nest nest, JsonObject inner)
    {
        if (nest.Kind != DefinitionSections.Flow || inner[nest.Kind] is not (null or JsonObject)
            || inner[nest.Kind] is JsonObject said && (said["model"] ?? said["of"]) is not null) return inner;
        var head = holder[DefinitionSections.Model] as JsonObject ?? holder;
        var model = holderKey.Length > 0 ? holderKey : Str(head["module"]) is { } module && Str(head["slug"]) is { } slug ? $"{module}.{slug}" : nest.Key;
        var named = (JsonObject)inner.DeepClone();
        if (named[nest.Kind] is not JsonObject flow) named[nest.Kind] = flow = new JsonObject();
        if (model == nest.Key) flow["model"] = model[(model.IndexOf('.') + 1)..]; else flow["of"] = model;
        return named;
    }

    /// <summary>The held definitions of a customer's <paramref name="mine"/> after a product update, each upgraded on its own; the ones the customer changed,
    /// added or removed are named in <paramref name="kept"/>.</summary>
    internal static JsonObject Upgraded(string kind, JsonObject? before, JsonObject mine, JsonObject now, List<string> kept,
        Func<Nest, JsonObject?, JsonObject, JsonObject, MemberUpgrade> upgrade)
    {
        static Dictionary<string, (Nest Nest, JsonObject Entry, JsonObject Payload)> By(string kind, JsonObject? payload)
            => payload is null ? [] : In(kind, payload).ToDictionary(e => e.Nest.Key, StringComparer.Ordinal);
        var (was, has, ships) = (By(kind, before), By(kind, mine), By(kind, now));
        var result = new JsonObject();
        foreach (var key in ships.Keys.Union(has.Keys, StringComparer.Ordinal))
        {
            var (b, m, n) = (was.GetValueOrDefault(key).Entry, has.GetValueOrDefault(key).Entry, ships.GetValueOrDefault(key).Entry);
            if (JsonNode.DeepEquals(m, n) || (before is null ? m is null : JsonNode.DeepEquals(m, b)))   // the product's
            {
                if (n is not null) result[key] = n.DeepClone();
                continue;
            }
            var nest = (m is null ? ships[key] : has[key]).Nest;
            if (m is null || n is null)
            {
                if (m is not null) result[key] = m.DeepClone();
                kept.Add(nest.Kind + " " + key);
                continue;
            }
            var own = upgrade(nest, was.GetValueOrDefault(key).Payload, has[key].Payload, ships[key].Payload);
            var entry = (JsonObject)n.DeepClone();
            foreach (var text in new[] { "title", "description" })
                if (!JsonNode.DeepEquals(m[text], b?[text]) && m[text] is { } said) entry[text] = said.DeepClone();
            entry["payload"] = JsonNode.Parse(own.PayloadJson);
            result[key] = entry;
            kept.AddRange(own.Kept);
        }
        return result;
    }

    /// <summary>The section of the definitions a <paramref name="kind"/> holds; null for a kind that holds none.</summary>
    public static string? SectionOf(string kind) => Sections.TryGetValue(kind, out var own) ? own.Section : null;

    private static DefinitionFieldError Wrong(string at, string message) => new(at, "wrong-type", "Def_Err_Type", message);
}
