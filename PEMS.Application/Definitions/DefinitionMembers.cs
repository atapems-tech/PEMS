using System.Text;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>What <see cref="DefinitionMembers.Upgrade"/> made: the container to publish, and the members that stay the customer's (by kind and key; the
/// head as its definition's kind and key).</summary>
/// <param name="IsDecided">A choice was made for a place both sides changed, so this is the answer also when it is what the customer has already.</param>
public sealed record MemberUpgrade(string PayloadJson, IReadOnlyList<string> Kept, bool IsDecided = false);

/// <summary>One definition that differs between two payloads of a row, by kind and key: <c>Before</c> null when it is added, <c>After</c> null when it is
/// removed.</summary>
public sealed record ChangedDefinition(string Kind, string Key, SectionedDefinition? Before, SectionedDefinition? After);

/// <summary>A definition holds many parts, so a customer who changed one of them must not stop the product upgrades of the others. Pure: the definition
/// store calls it when it ships over a customized row.</summary>
public static class DefinitionMembers
{
    /// <summary>One unit of a container: a member (<c>Section</c> = its member section, <c>Key</c> = its key) or the head (<c>Section</c> empty).</summary>
    public readonly record struct Unit(string Section, string Key)
    {
        public bool IsHead => Section.Length == 0;
    }

    /// <summary>The units of a definition: each member entry, each page or form of a readable section, and the head as one object of every section
    /// that is not a member section (absent when there is none). A module's <c>menu</c> section is a unit of its own (<c>Section</c> = menu, <c>Key</c> empty),
    /// so a customer who changed the module's settings still gets the product's menu, and the other way round.</summary>
    public static IReadOnlyDictionary<Unit, JsonNode> Units(string kind, JsonObject payload)
    {
        var units = new Dictionary<Unit, JsonNode>();
        var head = new JsonObject();
        foreach (var (name, value) in payload)
        {
            if (value is null) continue;
            if (IsWholeSection(kind, name)) units[new Unit(name, "")] = value.DeepClone();
            else if (IsMemberSection(kind, name) && value is JsonObject entries)
            {
                foreach (var (key, entry) in entries)
                    if (entry is not null) units[new Unit(name, key)] = entry;
            }
            else if (ModelSections.Is(kind, name))   // a page or form of a readable section, with the sources and actions written in it
            {
                foreach (var (key, entry) in ModelSections.Entries(value)) units[new Unit(name, key)] = entry;
                if (ModelSections.Addresses(value) is { } addresses) head[name] = addresses;
            }
            else head[name] = value.DeepClone();
        }
        if (head.Count > 0) units[new Unit("", kind)] = head;
        return units;
    }

    /// <summary>The members of <paramref name="published"/> a customer changed against <paramref name="shippedBefore"/> (the version shipped before it), by
    /// unit. With no version shipped before, every member that differs from <paramref name="shippedNow"/> counts as changed (nothing tells otherwise;
    /// the customer's stays).</summary>
    public static IReadOnlyList<Unit> Customized(string kind, JsonObject? shippedBefore, JsonObject published, JsonObject shippedNow)
    {
        var before = shippedBefore is null ? null : Units(kind, shippedBefore);
        var mine = Units(kind, published);
        var now = Units(kind, shippedNow);
        var found = new List<Unit>();
        foreach (var unit in mine.Keys.Concat(now.Keys).Concat(before?.Keys ?? []).Distinct())
        {
            var m = mine.GetValueOrDefault(unit);
            if (before is null ? m is null : JsonNode.DeepEquals(m, before.GetValueOrDefault(unit))) continue;   // as shipped: the product's
            // the customer's change is what the product ships now
            if (JsonNode.DeepEquals(m, now.GetValueOrDefault(unit))) continue;
            found.Add(unit);
        }
        return found;
    }

    /// <summary>The product upgrade of a customized row: <paramref name="shippedNow"/> with the customer's members of <paramref name="published"/>
    /// kept (<see cref="Customized"/>; a member the customer removed stays removed).</summary>
    public static MemberUpgrade Upgrade(string kind, string key, JsonObject? shippedBefore, JsonObject published, JsonObject shippedNow, bool additions = true)
    {
        JsonObject Own(JsonObject payload) => NestedDefinitions.Without(kind, payload);
        var own = UpgradeOwn(kind, key, shippedBefore is null ? null : Own(shippedBefore), Own(published), Own(shippedNow), additions);
        var kept = own.Kept.ToList();
        var nested = NestedDefinitions.Upgraded(kind, shippedBefore, published, shippedNow, kept,
            (nest, before, mine, now) => Upgrade(nest.Kind, nest.Key, before, mine, now, additions));
        if (nested.Count == 0 || JsonNode.Parse(own.PayloadJson) is not JsonObject whole) return new(own.PayloadJson, kept);
        whole[NestedDefinitions.SectionOf(kind)!] = nested;
        return new(whole.ToJsonString(), kept);
    }

    private static MemberUpgrade UpgradeOwn(string kind, string key, JsonObject? shippedBefore, JsonObject published, JsonObject shippedNow, bool additions)
    {
        var result = (JsonObject)shippedNow.DeepClone();
        var mine = Units(kind, published);
        var kept = new List<string>();
        var customized = Customized(kind, shippedBefore, published, shippedNow);
        foreach (var unit in customized)
        {
            var value = mine.GetValueOrDefault(unit)?.DeepClone();
            if (unit.IsHead)
            {
                // a field only the product changed is the product's: a module that is only switched off still gets its settings
                var pieces = Pieces(shippedBefore, published, shippedNow);
                TakeHead(kind, result, published, name => shippedBefore is not null && JsonNode.DeepEquals(published[name], shippedBefore[name]));
                if (pieces is not null) result[SharedPieces.Section] = pieces;
                if (additions && shippedBefore is not null)
                    TakeAdditions(kind, result, shippedBefore, shippedNow);
                // a model whose whole access the customer took away stays closed when its module gives one now: an empty access is an access of its own
                if (kind == DefinitionSections.Model && shippedBefore?[ModulePieces.Access] is not null && published[ModulePieces.Access] is null)
                    result[ModulePieces.Access] = new JsonObject();
                kept.Add(kind + " " + key);
                continue;
            }
            if (IsWholeSection(kind, unit.Section))
            {
                if (value is null) result.Remove(unit.Section); else result[unit.Section] = value;
                kept.Add(MenuSection.Kind + " " + MenuSection.KeyOf(kind, key, value));
                continue;
            }
            var held = DefinitionSections.Contained.GetValueOrDefault(unit.Section);
            // the customer's member stands beside the product's other ones, not beside an entry that gives it too
            if (held is not null && !ModelSections.IsShort(unit.Section, value ?? result[unit.Section]?[unit.Key]))
                ModelSections.Unfold(result, held, unit.Key);
            if (held == "component") TakeParameters(value?["payload"], result[unit.Section]?[unit.Key]?["payload"]);
            // the customer's page holds its details page itself
            if (held == "page" && (value?["payload"] ?? value)?["details"] is not null) TakeOut(result, held, unit.Key + PageDetails.Suffix);
            if (result[unit.Section] is not JsonObject target)
            {
                if (value is null) continue;
                result[unit.Section] = target = new JsonObject();
            }
            if (value is null) target.Remove(unit.Key);
            else target[unit.Key] = value;
            if (target.Count == 0) result.Remove(unit.Section);
            kept.Add((held ?? ModelArrangements.KindOf(result, unit.Section, unit.Key, value)) + " " + unit.Key);
        }
        return new(result.ToJsonString(), kept);
    }

    /// <summary>A page written for the product's component opens with the customer's one too: it takes the parameters it does not declare, never required, and
    /// the default a required one has now.</summary>
    private static void TakeParameters(JsonNode? mine, JsonNode? product)
    {
        if (mine is not JsonObject component || (product as JsonObject)?["parameters"] is not JsonObject newer) return;
        if (component["parameters"] is not JsonObject declared) component["parameters"] = declared = new JsonObject();
        foreach (var (name, spec) in newer)
            if (declared[name] is not JsonObject known)
            {
                if (spec?.DeepClone() is not JsonObject added) continue;
                added.Remove("required");
                declared[name] = added;
            }
            else if (On(known["required"]) && known["default"] is null && spec?["default"] is { } value) known["default"] = value.DeepClone();
    }

    /// <summary>The shared pieces: the product's, which its new parts use, with those the customer changed or made, and those only the customer's parts use
    /// still.</summary>
    private static JsonObject? Pieces(JsonObject? before, JsonObject mine, JsonObject now)
    {
        if (mine[SharedPieces.Section] is not JsonObject own) return now[SharedPieces.Section]?.DeepClone() as JsonObject;
        var pieces = now[SharedPieces.Section]?.DeepClone() as JsonObject ?? new JsonObject();
        foreach (var (name, piece) in own)
            if (!pieces.ContainsKey(name) || !JsonNode.DeepEquals(piece, before?[SharedPieces.Section]?[name])) pieces[name] = piece?.DeepClone();
        return pieces;
    }

    private static void TakeOut(JsonObject container, string kind, string key)
    {
        if (kind == DefinitionSections.Screen) return;   // a screen stands in its entry only
        ModelSections.Unfold(container, kind, key);
        var section = DefinitionSections.MemberSection(kind);
        if (container[section] is JsonObject members && members.Remove(key) && members.Count == 0) container.Remove(section);
    }

    private static void TakeHead(string kind, JsonObject target, JsonObject from, Func<string, bool> keep)
    {
        foreach (var name in target.Concat(from).Select(p => p.Key).Where(n => !IsMemberSection(kind, n) && !IsWholeSection(kind, n)).Distinct().ToList())
        {
            if (keep(name)) continue;
            var own = from[name]?.DeepClone();
            if (ModelSections.Is(kind, name))
            {
                own = new JsonObject(ModelSections.Entries(target[name]).Select(e => KeyValuePair.Create(e.Key, (JsonNode?)e.Value.DeepClone()))
                    .Concat(ModelSections.Addresses(own)?.Select(a => KeyValuePair.Create(a.Key, a.Value?.DeepClone())) ?? []));
                if (((JsonObject)own).Count == 0) own = null;
            }
            if (own is null) target.Remove(name); else target[name] = own;
        }
    }

    private static void TakeAdditions(string kind, JsonObject target, JsonObject before, JsonObject now)
    {
        JsonObject HeadOf(JsonObject from)
            => new(from.Where(p => !IsMemberSection(kind, p.Key) && !IsWholeSection(kind, p.Key) && !ModelSections.Is(kind, p.Key))
            .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        var head = HeadOf(target);
        DefinitionAdditions.Take(head, HeadOf(before), HeadOf(now));
        foreach (var (name, value) in head) target[name] = value?.DeepClone();
    }

    /// <summary>The findings of a definition, checked as the loader checks its file: its sections, then every part it gives by the check of its kind, each
    /// problem at its place in the definition.</summary>
    public static IReadOnlyList<DefinitionFieldError> ContainerErrors(string kind, string payloadJson, IReadOnlyDictionary<string, IDefinitionPart> kinds,
        DefinitionLimits limits, ModulePieces? modules = null)
    {
        if (ServedDefinitions.Parse(payloadJson) is not { } payload)
            return [new("", "invalid", "Def_Err_Invalid", "The payload is not a JSON object.")];
        var container = DefinitionSections.Expand(kind, "", payload, modules);
        var errors = new List<DefinitionFieldError>();
        foreach (var held in container.Definitions)
        {
            if (!kinds.TryGetValue(held.Kind, out var handler))
                { errors.Add(new(held.Place, "unknown-kind", "Def_Err_UnknownKind", $"'{held.Kind}' is not a registered definition kind.")); continue; }
            if (Encoding.UTF8.GetByteCount(held.PayloadJson) > limits.MaxPayloadBytes)
                { errors.Add(new(held.Place, "too-large", "Def_Err_TooLarge", $"The payload is larger than {limits.MaxPayloadBytes} bytes.")); continue; }
            errors.AddRange(handler.Validate(held.PayloadJson, limits).Select(e => e with { Pointer = held.At(e.Pointer) }));
        }
        errors.AddRange(StepNames.Problems(container.Definitions));
        errors.AddRange(RowAddresses.Problems(container.Definitions));
        return [.. container.Problems, .. Stored(errors, payload)];
    }

    private static IEnumerable<DefinitionFieldError> Stored(IEnumerable<DefinitionFieldError> found, JsonObject payload)
        => found.Select(e => e with { Pointer = PartShapes.StoredPlace(payload, e.Pointer) });

    /// <summary>The findings of the keyed checks (<see cref="IDefinitionKeyedCheck"/>) on every part a definition gives, each at its place in it. The store
    /// and the definition editor ask it.</summary>
    public static async Task<IReadOnlyList<DefinitionFieldError>> KeyedErrorsAsync(string appKey, string kind, string key, string payloadJson,
        IReadOnlyCollection<IDefinitionKeyedCheck> checks, CancellationToken ct)
    {
        var found = new List<DefinitionFieldError>();
        foreach (var held in Expanded(kind, key, payloadJson))
            found.AddRange((await PartErrorsAsync(held.AppKey ?? appKey, held.Kind, held.Key, held.PayloadJson, checks, ct))
                .Select(e => e with { Pointer = held.At(e.Pointer) }));
        if (kind == DefinitionSections.Module)   // the pieces it shares with others
            found.AddRange(await PartErrorsAsync(appKey, SharedPieces.Section, key, payloadJson, checks, ct));
        return found.Count > 0 && ServedDefinitions.Parse(payloadJson) is { } payload ? Stored(found, payload).ToList() : found;
    }

    /// <summary>The findings of the keyed checks on one part, or on the head, by its own document.</summary>
    public static async Task<IReadOnlyList<DefinitionFieldError>> PartErrorsAsync(string appKey, string kind, string key, string payloadJson,
        IReadOnlyCollection<IDefinitionKeyedCheck> checks, CancellationToken ct)
    {
        var found = new List<DefinitionFieldError>();
        foreach (var check in checks.Where(c => c.Kind == kind)) found.AddRange(await check.CheckAsync(appKey, key, payloadJson, ct));
        return found;
    }

    /// <summary>The references of a definition: those of every part it gives.</summary>
    public static IReadOnlyList<DefinitionRef> References(string kind, string payloadJson, IReadOnlyDictionary<string, IDefinitionPart> kinds)
        => Expanded(kind, "", payloadJson).Where(d => kinds.ContainsKey(d.Kind)).SelectMany(d => kinds[d.Kind].References(d.PayloadJson)).Distinct().ToList();

    /// <summary>The compatibility findings (<see cref="DefinitionCompatibility.Analyze"/>) between two payloads of <paramref name="kind"/>.</summary>
    public static IReadOnlyList<ImpactItem> Compatibility(string kind, string key, string fromJson, string toJson)
    {
        var before = Given(kind, key, fromJson);
        var items = new List<ImpactItem>();
        foreach (var now in Expanded(kind, key, toJson))
            if (before.TryGetValue((now.Kind, now.Key), out var old))
                items.AddRange(DefinitionCompatibility.Analyze(now.Kind, old.PayloadJson, now.PayloadJson).Select(i => i with { Path = now.At(i.Path) }));
        return items;
    }

    /// <summary>The parts (by kind and key) that differ between two payloads of one row: changed, added (<c>Before</c> null) or removed (<c>After</c> null);
    /// an envelope text of a member counts too.</summary>
    public static IReadOnlyList<ChangedDefinition> Changed(string kind, string key, string? fromJson, string toJson)
    {
        var after = Given(kind, key, toJson);
        var before = fromJson is null ? new() : Given(kind, key, fromJson);
        return before.Keys.Union(after.Keys)
            .Select(id => new ChangedDefinition(id.Kind, id.Key, before.GetValueOrDefault(id), after.GetValueOrDefault(id)))
            .Where(c => !Same(c.Before, c.After)).ToList();
    }

    /// <summary>The container <paramref name="currentJson"/> with only the definition (<paramref name="kind"/>, <paramref name="key"/>) as
    /// <paramref name="sourceJson"/>, another payload of the same container, holds it. Null when the source does not hold it.</summary>
    public static string? WithMember(string containerKind, string containerKey, string currentJson, string sourceJson, string kind, string key)
    {
        if (ServedDefinitions.Parse(currentJson) is not { } current || ServedDefinitions.Parse(sourceJson) is not { } source) return null;
        if (DefinitionSections.Locate(containerKind, containerKey, source, kind, key) is not { } held) return null;
        if (held.Nest is { } nest)
        {
            var given = NestedDefinitions.EntryIn(source, nest)!;
            var there = NestedDefinitions.EntryIn(current, nest);
            if (there?["payload"] is not JsonObject inner)
            {
                NestedDefinitions.EntryIn(current, nest, make: true);
                current[nest.Section]![nest.Key] = given.DeepClone();
                return current.ToJsonString();
            }
            var sourcePayload = given["payload"]!.ToJsonString();
            if ((held.Whole ? sourcePayload : WithMember(nest.Kind, nest.Key, inner.ToJsonString(), sourcePayload, kind, key)) is not { } changed) return null;
            there["payload"] = JsonNode.Parse(changed);
            if (held.Own)
                foreach (var text in new[] { "title", "description" })
                    if (given[text] is { } said) there[text] = said.DeepClone(); else there.Remove(text);
            return current.ToJsonString();
        }
        if (held.Own)
        {
            TakeHead(containerKind, current, source, _ => false);
            return current.ToJsonString();
        }
        if (MenuSection.Holds(held))   // a menu is the whole section
        {
            current[MenuSection.Name] = source[MenuSection.Name]!.DeepClone();
            return current.ToJsonString();
        }
        var parts = JsonPointer.Segments(held.Pointer);   // its section and its entry there
        if (!held.Made) ModelSections.Unfold(current, kind, key);
        else if (current[parts[0]]?[parts[1]] is not JsonObject there || there.ContainsKey("payload") || ModelArrangements.Is(source, held.Pointer))
            foreach (var given in DefinitionSections.Expand(containerKind, containerKey, source).Definitions.Where(d => d.Pointer == held.Pointer))
                TakeOut(current, given.Kind, given.Key);
        if (current[parts[0]] is not JsonObject target) current[parts[0]] = target = new JsonObject();
        target[parts[1]] = ((JsonObject)source[parts[0]]!)[parts[1]]!.DeepClone();
        return current.ToJsonString();
    }

    /// <summary>The definitions the published payload gives and the new one does not (<see cref="Changed"/>).</summary>
    public static IReadOnlyList<SectionedDefinition> Removed(string kind, string key, string fromJson, string toJson)
        => Changed(kind, key, fromJson, toJson).Where(c => c.After is null).Select(c => c.Before!).ToList();

    private static Dictionary<(string Kind, string Key), SectionedDefinition> Given(string kind, string key, string payloadJson)
        => Expanded(kind, key, payloadJson).GroupBy(d => (d.Kind, d.Key)).ToDictionary(g => g.Key, g => g.First());

    private static IReadOnlyList<SectionedDefinition> Expanded(string kind, string key, string payloadJson)
        => ServedDefinitions.Parse(payloadJson) is { } payload && DefinitionSections.IsContainerKind(kind) ? DefinitionSections.Expand(kind, key, payload).Definitions : [];

    public static void Retitle(JsonObject container, SectionedDefinition held, string titleJson, string? descriptionJson)
    {
        if (held.Nest is { } nest && !held.Own)
        {
            if (NestedDefinitions.PayloadIn(container, nest) is { } inner) Retitle(inner, held with { Nest = null }, titleJson, descriptionJson);
            return;
        }
        if (held.Own && held.Nest is null || MenuSection.Holds(held) || JsonNode.Parse(titleJson) is not JsonObject title) return;
        if ((held.Nest is { } own ? NestedDefinitions.EntryIn(container, own) : container[held.Pointer.Split('/')[1]]?[held.Key]) is not JsonObject entry)
            return;
        entry["title"] = title;
        if (descriptionJson is null) entry.Remove("description");
        else entry["description"] = JsonNode.Parse(descriptionJson);
    }

    private static bool Same(SectionedDefinition? a, SectionedDefinition? b)
        => a is not null && b is not null && a.Version == b.Version && a.AppKey == b.AppKey && SameJson(a.PayloadJson, b.PayloadJson)
            && SameJson(a.TitleJson, b.TitleJson) && SameJson(a.DescriptionJson, b.DescriptionJson);

    /// <summary>True when two JSON texts say the same, whatever their spelling.</summary>
    public static bool SameJson(string? a, string? b)
    {
        if (a == b) return true;
        if (a is null || b is null) return false;
        try { return JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b)); }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>The place of a member's entry in its container (its pointer without <c>/payload</c>); the head's is its section.</summary>
    public static string EntryOf(SectionedDefinition held, string containerKind = "")
        => held.Nest is { } nest ? held.Own ? nest.Entry : nest.At + EntryOf(held with { Nest = null }, nest.Kind)
            : held.Own ? "/" + containerKind : MenuSection.Holds(held) ? MenuSection.Place : held.Made ? held.Pointer
            : held.Pointer[..held.Pointer.LastIndexOf('/')];

    private static bool IsWholeSection(string kind, string name) => name == MenuSection.Name && MenuSection.In(kind);

    private static bool IsMemberSection(string kind, string name) => NestedDefinitions.IsSection(kind, name)
        || DefinitionSections.Contained.ContainsKey(name) && DefinitionSections.Sections.TryGetValue(kind, out var s) && s.Contains(name);
}
