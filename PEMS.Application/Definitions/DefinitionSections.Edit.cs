using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The places of a definition: which parts it holds, what a change of one of them writes, and what no reader knows.</summary>
public static partial class DefinitionSections
{
    /// <summary>Claims (kind, key) for <paramref name="source"/> in <paramref name="owners"/>: false, with the other source, when another file or container
    /// already holds it.</summary>
    public static bool Claim(IDictionary<(string Kind, string Key), string> owners, string kind, string key, string source, out string? other)
    {
        if (owners.TryGetValue((kind, key), out other) && other != source) return false;
        owners[(kind, key)] = source;
        other = null;
        return true;
    }

    /// <summary>The (kind, key) that two sources hold, each with both sources (the light test and the converter's self-check read the same rule as the
    /// loader).</summary>
    public static IReadOnlyList<(string Kind, string Key, string First, string Second)> Duplicates(IEnumerable<(string Source, string Kind, string Key)> items)
    {
        var owners = new Dictionary<(string Kind, string Key), string>();
        var duplicates = new List<(string, string, string, string)>();
        foreach (var (source, kind, key) in items)
            if (!Claim(owners, kind, key, source, out var other)) duplicates.Add((kind, key, other!, source));
        return duplicates;
    }

    /// <summary>The head of a stored payload as the engines read it, or null.</summary>
    public static string? HeadOf(string kind, string key, string payloadJson)
        => JsonNode.Parse(payloadJson) is JsonObject payload ? Head(kind, key, WrittenOut(payload, []))?.PayloadJson : null;

    /// <summary>The part (<paramref name="kind"/>, <paramref name="key"/>) the definition holds (a member or its head), or null.</summary>
    public static SectionedDefinition? Locate(string containerKind, string containerKey, JsonObject payload, string kind, string key)
    {
        var parts = Expand(containerKind, containerKey, payload).Definitions;
        return parts.FirstOrDefault(d => d.Kind == kind && d.Key == key)
            ?? NestedDefinitions.WithoutHead(containerKind, payload, parts).FirstOrDefault(d => d.Kind == kind && d.Key == key);
    }

    /// <summary>A new screen that holds one part, for a part made on its own (a page, form, data source, action or component); null for a kind no screen
    /// holds.</summary>
    public static JsonObject? ScreenOf(string kind, string key, JsonObject payload)
        => Contained.FirstOrDefault(c => c.Value == kind && Sections[Screen].Contains(c.Key)).Key is { } section
            ? new JsonObject { [section] = new JsonObject { [key] = new JsonObject { ["payload"] = payload.DeepClone() } } } : null;

    /// <summary>Puts the document <paramref name="flat"/> of a part back where <paramref name="held"/> came from (<see cref="Expand"/> backwards).</summary>
    public static string? Replace(string containerKind, JsonObject payload, SectionedDefinition held, JsonObject flat)
    {
        if (held.Nest is { } nest)
            return NestedDefinitions.PayloadIn(payload, nest) is { } inner ? held.Whole ? SharedPieces.Edit(inner, all => Become(all, flat))
                : Replace(nest.Kind, inner, held with { Nest = null }, flat)
                : $"The {nest.Kind} '{nest.Key}' is not in the {containerKind} any more.";
        if (MenuSection.Holds(held)) return MenuSection.Replace(containerKind, held, payload, flat);
        if (!held.Own) return ReplaceMember(containerKind, payload, held, flat);
        if (containerKind != held.Kind) return $"The {held.Kind} '{held.Key}' is not the head of this {containerKind}.";
        var before = JsonNode.Parse(held.PayloadJson) as JsonObject ?? [];
        if (Heads[held.Kind] is not { } rows)
        {
            if (payload[containerKind] is not JsonObject head) payload[containerKind] = head = [];
            var written = head.Where(p => !HeadOwn.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            foreach (var name in written.Keys) head.Remove(name);
            foreach (var (name, value) in flat)
                if (!HeadOwn.Contains(name)) head[name] = KeptShort.Of(written.GetValueOrDefault(name), before[name], value);
        }
        else
        {
            if (flat.Select(p => p.Key).FirstOrDefault(n => !rows.ContainsKey(n)) is { } unknown)
                return $"'{unknown}' has no section for a {held.Kind} (the mapping table of chapter 14).";
            WriteOutPieces(payload, rows, before, flat);
            foreach (var (name, row) in rows) ReplaceSection(payload, name, row, before, flat, containerKind == Model);
            if (containerKind == Model) AdoptedColumns.KeepOwn((payload["storage"] as JsonObject)?["adopt"] as JsonObject, flat);
        }
        return null;
    }

    private static string? Become(JsonObject document, JsonObject other)
    {
        document.Clear();
        foreach (var (name, value) in other) document[name] = value?.DeepClone();
        return null;
    }

    private static string? ReplaceMember(string containerKind, JsonObject payload, SectionedDefinition held, JsonObject flat)
    {
        if (held.Made)   // the edited document no longer follows from the entry
        {
            if (ModelArrangements.Unfold(payload, held) is { } entry) { entry[Screen] = flat.DeepClone(); return null; }   // a screen stays in its entry
            ModelSections.Unfold(payload, held.Kind, held.Key);
        }
        if (payload[MemberSection(held.Kind)] is not JsonObject entries || entries[held.Key] is not JsonObject member)
            return $"The {held.Kind} '{held.Key}' is not in the {containerKind} any more.";
        member["payload"] = KeptShort.Of(member["payload"], JsonNode.Parse(held.PayloadJson), flat);
        return null;
    }

    private static void ReplaceSection(JsonObject payload, string name, (string Section, string? Property) place, JsonObject before, JsonObject flat,
        bool isModel)
    {
        var (section, property) = place;
        if (flat.ContainsKey(name) && property is not null && JsonNode.DeepEquals(before[name], flat[name])
            && (payload[section] is JsonObject written ? !written.ContainsKey(property) : !payload.ContainsKey(section)))
            return;   // the section says it in its short form, or the module does
        if (!flat.ContainsKey(name))
        {
            if (property is null) payload.Remove(section);
            else (payload[section] as JsonObject)?.Remove(property);
            return;
        }
        var value = flat[name]?.DeepClone();
        if (section == "fields" && isModel)
        {
            value = KeptShort.Of(payload[section], before[name], value);
            StandardTexts.TakeOut(value, payload[section]);
        }
        else value = KeptShort.Of(property is null ? payload[section] : (payload[section] as JsonObject)?[property], before[name], value);
        if (property is null) payload[section] = value;
        else
        {
            if (payload[section] is not JsonObject target) payload[section] = target = new JsonObject();
            target[property] = value;
        }
    }

    private static void WriteOutPieces(JsonObject payload, IReadOnlyDictionary<string, (string Section, string? Property)> rows, JsonObject before,
        JsonObject flat)
    {
        foreach (var section in rows.Where(r => r.Value.Property is not null).GroupBy(r => r.Value.Section, StringComparer.Ordinal))
        {
            var given = !payload.ContainsKey(section.Key) && section.Any(r => before[r.Key] is not null);
            if (!given && (payload[section.Key] is not JsonObject written || !written.ContainsKey(SharedPieces.Use))) continue;
            if (section.All(r => JsonNode.DeepEquals(before[r.Key], flat[r.Key]))) continue;
            payload[section.Key] = new JsonObject(section.Where(r => before[r.Key] is not null).DistinctBy(r => r.Value.Property)
                .Select(r => KeyValuePair.Create(r.Value.Property!, before[r.Key]?.DeepClone())));
        }
    }

    /// <summary>Changes the part (<paramref name="kind"/>, <paramref name="key"/>) inside <paramref name="payload"/>: <paramref name="change"/> gets its
    /// document and answers a problem or null.</summary>
    public static string? Edit(string containerKind, string containerKey, JsonObject payload, string kind, string key, Func<JsonObject, string?> change)
    {
        var held = Locate(containerKind, containerKey, payload, kind, key);
        if (held is null && containerKind == kind && containerKey == key)
            held = new(kind, key, "{}", null, null, null, "");   // the first word a definition says of itself makes its head
        if (held is null) return $"The {kind} '{key}' is not in the {containerKind} '{containerKey}'.";
        if (JsonNode.Parse(held.PayloadJson) is not JsonObject flat) return $"The {kind} '{key}' is not a JSON object.";
        return change(flat) ?? Replace(containerKind, payload, held, flat);
    }

    /// <summary>The places of a definition that nothing reads. A place whose value is the same in <paramref name="published"/> is not named: a row
    /// already stored is never refused for it (the start only logs it).</summary>
    public static IReadOnlyList<UnreadPlace> Unread(string kind, JsonObject payload, JsonObject? published = null)
    {
        var found = new List<UnreadPlace>();
        if (!IsContainerKind(kind)) return found;
        foreach (var (nest, _, inner) in NestedDefinitions.In(kind, payload))
            found.AddRange(Unread(nest.Kind, inner, published is null ? null : NestedDefinitions.PayloadIn(published, nest))
                .Select(place => place with { Pointer = nest.At + place.Pointer }));
        payload = NestedDefinitions.Without(kind, payload);
        (payload, published) = (SharedPieces.Whole(payload, []), published is null ? null : SharedPieces.Whole(published, []));
        var rows = Heads[kind];
        var whole = (rows?.Values ?? []).Where(r => r.Property is null).Select(r => r.Section).ToHashSet(StringComparer.Ordinal);
        var parts = (rows?.Values ?? []).Where(r => r.Property is not null).GroupBy(r => r.Section, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Property!).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        void Unknown(JsonNode? node, string section, IEnumerable<string> path, IReadOnlySet<string> allowed, string place)
        {
            if (node is not JsonObject o) return;
            foreach (var (prop, inner) in o)
                if (!(inner is null || (inner is JsonObject && ModelSections.Is(kind, section))) && !allowed.Contains(prop)
                    && !SameAt(published, [section, .. path, prop], inner)) found.Add(new(place + "/" + Escape(prop), prop, false));
        }
        foreach (var (name, value) in payload)
        {
            // an unknown section is told by Expand; a member section by its part
            if (!Sections[kind].Contains(name) || Contained.ContainsKey(name) || !Filled(value)) continue;
            if (kind == Model && name == ModelImportSection.Name) continue;   // read whole by ModelImportSection
            var at = "/" + Escape(name);
            // its entries are read by ModelSections
            if (ModelSections.Is(kind, name))
                { Unknown(value, name, [], parts.GetValueOrDefault(name) ?? new HashSet<string>(StringComparer.Ordinal), at); continue; }
            if (MenuSection.In(kind) && name == MenuSection.Name)
            {
                var (list, inside, around) = kind == Module ? ("items", MenuSection.ItemProperties, MenuSection.SectionProperties)
                    : ("links", MenuSection.PlaceProperties, value?["links"] is null ? MenuSection.PlaceProperties
                        : new HashSet<string>(StringComparer.Ordinal) { "links" });
                Unknown(value, name, [], around, at);
                if (value?[list] is JsonArray items)
                    for (var i = 0; i < items.Count; i++)
                        Unknown(items[i], name, [list, i.ToString(System.Globalization.CultureInfo.InvariantCulture)], inside, $"{at}/{list}/{i}");
                continue;
            }
            if (kind == Module && name == ModulePieces.Access) continue;   // read whole by ModulePieces
            if (kind == Module && name == "contents") { Unknown(value, name, [], ModuleContents.Lists.Keys.ToHashSet(StringComparer.Ordinal), at); continue; }
            if (name == kind)
            {
                if (rows is null) continue;   // reads everything
                var known = new HashSet<string>(HeadOwn.Concat(parts.GetValueOrDefault(name) ?? []), StringComparer.Ordinal);
                Unknown(value, name, [], known, at);
                continue;
            }
            if (whole.Contains(name)) continue;
            if (parts.TryGetValue(name, out var props)) { Unknown(value, name, [], props, at); continue; }
            if (!SameAt(published, [name], value)) found.Add(new(at, name, true));
        }
        return found;
    }

    private static bool Filled(JsonNode? value) => value switch
    {
        null => false,
        JsonObject o => o.Count > 0,
        JsonArray a => a.Count > 0,
        _ => true,
    };

    private static bool SameAt(JsonNode? root, IReadOnlyList<string> path, JsonNode? value)
    {
        var node = root;
        foreach (var step in path)
            node = node switch
            {
                JsonObject o => o[step],
                JsonArray a when int.TryParse(step, out var i) && i >= 0 && i < a.Count => a[i],
                _ => null,
            };
        return node is not null && JsonNode.DeepEquals(node, value);
    }

    private static string Unescape(string key) => key.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);

    public static string Escape(string key) => key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
}
