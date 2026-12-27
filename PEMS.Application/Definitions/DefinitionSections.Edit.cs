using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The places of a container: which documents it holds, what a change of one of them writes, and what no reader knows.</summary>
public static partial class DefinitionSections
{
    /// <summary>
    /// Claims (kind, key) for <paramref name="source"/> in <paramref name="owners"/>: false, with the other source, when another file or container already
    /// holds it (one owner per definition; the loader reports it as a start problem).
    /// </summary>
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

    /// <summary>
    /// what a stored row of <paramref name="kind"/> serves as itself. A row of an old kind, or a container of today's flat shape, is its own payload; a
    /// sectioned container is not served as itself but by the definitions it gives, so it gives back its head when that head is the same kind and key (a model,
    /// a screen or a module kept under its old key), else null.
    /// </summary>
    public static string? FlatOf(string kind, string key, string payloadJson)
    {
        if (!IsContainerKind(kind)) return payloadJson;
        JsonObject? payload;
        try { payload = JsonNode.Parse(payloadJson) as JsonObject; }
        catch (System.Text.Json.JsonException) { return payloadJson; }
        if (payload is null || !IsSectioned(kind, payload)) return payloadJson;
        return Head(kind, key, WrittenOut(payload, [])) is { } head && head.Kind == kind && head.Key == key ? head.PayloadJson : null;
    }

    /// <summary>True when a stored row is a sectioned container (served only by the definitions it gives, never as itself).</summary>
    public static bool IsStoredContainer(string kind, string payloadJson)
    {
        if (!IsContainerKind(kind)) return false;
        try { return JsonNode.Parse(payloadJson) is JsonObject payload && IsSectioned(kind, payload); }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>The old definition (<paramref name="kind"/>, <paramref name="key"/>) the container holds (a member or its head), or null.</summary>
    public static SectionedDefinition? Locate(string containerKind, string containerKey, JsonObject payload, string kind, string key)
        => Expand(containerKind, containerKey, payload).Definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key);

    /// <summary>
    /// puts the old document <paramref name="flat"/> back where <paramref name="held"/> came from, the reverse of <see cref="Expand"/>: a member's payload in
    /// its section (its version, title and description stay), or the head spread over the sections by the mapping table <see cref="Heads"/>, with
    /// <c>origin.props</c> following its property names. A property of the old document that a place no longer has is removed from it; what the converter added
    /// (<c>module</c>, <c>slug</c>, <c>origin</c>, a record type's <c>model.legacy</c>, a record workflow's <c>legacy</c>) stays. Answers the problem, or null.
    /// The old-key edit path uses it, so an edit of an old key lands in its container.
    /// </summary>
    public static string? Replace(string containerKind, JsonObject payload, SectionedDefinition held, JsonObject flat)
    {
        if (MenuSection.Holds(held)) return MenuSection.Replace(containerKind, held, payload, flat);
        if (!held.Own) return ReplaceMember(containerKind, payload, held, flat);
        if (!IsContainerKind(containerKind) || payload[containerKind] is not JsonObject head || !Heads.TryGetValue(held.Kind, out var rows))
            return $"The {held.Kind} '{held.Key}' is not the head of this {containerKind}.";
        var origin = head["origin"] as JsonObject;
        var before = JsonNode.Parse(held.PayloadJson) as JsonObject ?? [];
        if (rows is null)
        {
            var written = head.Where(p => !HeadOwn.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            foreach (var name in written.Keys) head.Remove(name);
            foreach (var (name, value) in flat)
                if (!HeadOwn.Contains(name)) head[name] = KeptShort.Of(written.GetValueOrDefault(name), before[name], value);
        }
        else
        {
            if (flat.Select(p => p.Key).FirstOrDefault(n => !rows.ContainsKey(n)) is { } unknown)
                return $"'{unknown}' has no section for a {held.Kind} (the mapping table of chapter 14).";
            var named = (origin?["props"] as JsonArray)?.Select(Word).ToHashSet(StringComparer.Ordinal);
            WriteOutPieces(payload, rows, before, flat);
            foreach (var place in rows.GroupBy(r => r.Value, r => r.Key)) ReplaceSection(payload, place, held, before, flat, containerKind == Model, named);
        }
        if (origin is not null)
        {
            // the names keep their order and new ones follow, so a document that comes back with its properties sorted (an import) gives the same container
            var old = (origin["props"] as JsonArray ?? []).Select(Word).OfType<string>().Where(flat.ContainsKey).ToList();
            origin["props"] = new JsonArray(old.Concat(flat.Select(p => p.Key)).Distinct(StringComparer.Ordinal).Select(p => (JsonNode?)JsonValue.Create(p))
                .ToArray());
        }
        return null;
    }

    /// <summary>The edit of a member goes into its section, or into the entry that gives it.</summary>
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

    /// <summary>One section, or one property of it, takes what the edited document says under one of the <paramref name="place"/> names.</summary>
    private static void ReplaceSection(JsonObject payload, IGrouping<(string Section, string? Property), string> place, SectionedDefinition held,
        JsonObject before, JsonObject flat, bool isModel, HashSet<string?>? named)
    {
        var (section, property) = place.Key;
        var name = place.FirstOrDefault(flat.ContainsKey);
        if (name is not null && property is not null && JsonNode.DeepEquals(before[name], flat[name])
            && (payload[section] is JsonObject written ? !written.ContainsKey(property) : !payload.ContainsKey(section)))
            return;   // the section says it in its short form, or the module does
        if (name is null)
        {
            // a record workflow's legacy is the converter's stage map, not a property of the old document: it stays
            if (section == "legacy" && held.Kind == "workflow" && named is not null && !named.Contains("legacy")) return;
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

    /// <summary>A section that is one shared piece, or that the module gives, and is edited no longer is that piece: it is written out, property by property,
    /// before the edit goes in.</summary>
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

    /// <summary>
    /// changes the old definition (<paramref name="kind"/>, <paramref name="key"/>) inside the container <paramref name="payload"/>: <paramref name="change"/>
    /// gets its old document and answers a problem or null; the changed document is put back by <see cref="Replace"/>. The designers edit an old key held by a
    /// container through this.
    /// </summary>
    public static string? Edit(string containerKind, string containerKey, JsonObject payload, string kind, string key, Func<JsonObject, string?> change)
    {
        if (Locate(containerKind, containerKey, payload, kind, key) is not { } held)
            return $"The {kind} '{key}' is not in the {containerKind} '{containerKey}'.";
        if (JsonNode.Parse(held.PayloadJson) is not JsonObject flat) return $"The {kind} '{key}' is not a JSON object.";
        return change(flat) ?? Replace(containerKind, payload, held, flat);
    }

    /// <summary>
    /// the places of a sectioned container that nothing reads: a filled section no row of <see cref="Heads"/> (for the head's old kind) and no member section
    /// reads (<c>Section</c> true; for example a model's <c>numbering</c>, a flow's <c>actors</c>, a module's <c>settings</c>), and an unknown property inside
    /// a section that is read (<c>Section</c> false; in the head section, a section read property by property, the <c>menu</c> and its entries, the module's
    /// <c>contents</c>). A place whose value is the same in
    /// <paramref name="published"/> is not named: a row already stored is never refused for it (the start only logs it). The module's <c>contents</c> is the
    /// converter's list of the module's models, flows and screens (chapter 14): kept, only its shape is asked.
    /// </summary>
    public static IReadOnlyList<UnreadPlace> Unread(string kind, JsonObject payload, JsonObject? published = null)
    {
        var found = new List<UnreadPlace>();
        if (!IsContainerKind(kind) || !IsSectioned(kind, payload)) return found;
        (payload, published) = (SharedPieces.Whole(payload, []), published is null ? null : SharedPieces.Whole(published, []));
        if (HeadKind(kind, payload) is not { } oldKind) return found;
        var rows = oldKind == "page" ? null : Heads[oldKind];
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
            // an unknown section is told by Expand; a member section by its old kind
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
                if (oldKind == "screen") continue;   // reads everything
                // the converter's own properties, then what the head's old kind reads
                var known = new HashSet<string>(HeadOwn.Concat(parts.GetValueOrDefault(name) ?? []), StringComparer.Ordinal);
                if (oldKind == "record-type") known.Add("legacy");
                Unknown(value, name, [], known, at);
                continue;
            }
            if (whole.Contains(name)) continue;
            if (parts.TryGetValue(name, out var props)) { Unknown(value, name, [], props, at); continue; }
            if (!SameAt(published, [name], value)) found.Add(new(at, name, true));
        }
        return found;
    }

    /// <summary>The old kind the head of a container stands for; null when its origin is broken, which <see cref="Expand"/> tells.</summary>
    private static string? HeadKind(string kind, JsonObject payload)
        => (payload[kind] as JsonObject)?["origin"] is not { } origin ? DefaultOrigin[kind]
            : Word((origin as JsonObject)?["kind"]) is { } named && (Heads.ContainsKey(named) || named == "page") ? named : null;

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
