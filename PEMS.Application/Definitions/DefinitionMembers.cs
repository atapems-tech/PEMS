using System.Text;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>What <see cref="DefinitionMembers.Upgrade"/> made: the container to publish, and the members that stay the customer's (by old kind and key; the head as its container kind and key).</summary>
public sealed record MemberUpgrade(string PayloadJson, IReadOnlyList<string> Kept);

/// <summary>SCRUM-767: one definition that differs between two payloads of a row, by old kind and key: <c>Before</c> null when it is added, <c>After</c> null when it is removed.</summary>
public sealed record ChangedDefinition(string Kind, string Key, SectionedDefinition? Before, SectionedDefinition? After);

/// <summary>
/// SCRUM-1316 (customization per member, docs/guidelines/14-four-kinds-structure.md section 10): a stored container holds many old definitions, so a customer who changed one of them
/// must not stop the product upgrades of the others. Customization is told per member: a member (an entry of a member section, keyed by its old key) or the head (the container's
/// other sections) is customized when the published container differs from the version shipped before in that member. A product upgrade takes the new shipped container and keeps
/// only the customized members (a three-way merge, member by member). A customized form member keeps the product's platform fields as before (<see cref="FormOwnership.Merge"/>).
/// Pure: the definition store calls it when it ships a container over a customized row.
/// </summary>
public static class DefinitionMembers
{
    /// <summary>One unit of a container: a member (<c>Section</c> = its member section, <c>Key</c> = its old key) or the head (<c>Section</c> empty).</summary>
    public readonly record struct Unit(string Section, string Key)
    {
        public bool IsHead => Section.Length == 0;
    }

    /// <summary>
    /// The units of a sectioned container: each member entry, each page or form of a readable section (SCRUM-1328, <see cref="ModelSections"/>), and the head as one object of every
    /// section that is not a member section (absent when there is none). SCRUM-1250: a module's
    /// <c>menu</c> section is a unit of its own (<c>Section</c> = menu, <c>Key</c> empty), so a customer who changed the module's settings still gets the product's menu, and the other way round.
    /// </summary>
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
                foreach (var (oldKey, entry) in entries)
                    if (entry is not null) units[new Unit(name, oldKey)] = entry;
            }
            else if (ModelSections.Is(kind, name))   // SCRUM-1328: a page or form of a readable section, with the sources and actions written in it
            {
                foreach (var (key, entry) in ModelSections.Entries(value)) units[new Unit(name, key)] = entry;
                if (ModelSections.Addresses(value) is { } addresses) head[name] = addresses;
            }
            else head[name] = value.DeepClone();
        }
        if (head.Count > 0) units[new Unit("", kind)] = head;
        return units;
    }

    /// <summary>
    /// The members of <paramref name="published"/> a customer changed against <paramref name="shippedBefore"/> (the version shipped before it), by unit. With no sectioned version shipped
    /// before, every member that differs from <paramref name="shippedNow"/> counts as changed (nothing tells otherwise; the customer's stays).
    /// </summary>
    public static IReadOnlyList<Unit> Customized(string kind, JsonObject? shippedBefore, JsonObject published, JsonObject shippedNow)
    {
        var before = shippedBefore is not null && DefinitionSections.IsSectioned(kind, shippedBefore) ? Units(kind, shippedBefore) : null;
        var mine = Units(kind, published);
        var now = Units(kind, shippedNow);
        var found = new List<Unit>();
        foreach (var unit in mine.Keys.Concat(now.Keys).Concat(before?.Keys ?? []).Distinct())
        {
            var m = mine.GetValueOrDefault(unit);
            if (before is null ? m is null : JsonNode.DeepEquals(m, before.GetValueOrDefault(unit))) continue;   // as shipped: the product's
            if (JsonNode.DeepEquals(m, now.GetValueOrDefault(unit))) continue;                                     // the customer's change is what the product ships now
            found.Add(unit);
        }
        return found;
    }

    /// <summary>
    /// The product upgrade of a customized container row: <paramref name="shippedNow"/> with the customer's members of <paramref name="published"/> kept (<see cref="Customized"/>; a member
    /// the customer removed stays removed). A published version of today's flat shape under the same kind and key (a model, screen or module customized before the move) is the head: it
    /// goes into the shipped container's head (<see cref="DefinitionSections.Replace"/>), so the members are served from the container. Null when <paramref name="shippedNow"/> is not
    /// sectioned or the flat document cannot be put into its head (the row is then kept as it is). SCRUM-1415: a customized head gets what the product adds to it
    /// (<see cref="DefinitionAdditions"/>), unless <paramref name="additions"/> is false.
    /// </summary>
    public static MemberUpgrade? Upgrade(string kind, string key, JsonObject? shippedBefore, JsonObject published, JsonObject shippedNow, bool additions = true)
    {
        if (!DefinitionSections.IsContainerKind(kind) || !DefinitionSections.IsSectioned(kind, shippedNow)) return null;
        var result = (JsonObject)shippedNow.DeepClone();
        if (!DefinitionSections.IsSectioned(kind, published))
        {
            if (shippedBefore is not null && !DefinitionSections.IsSectioned(kind, shippedBefore) && JsonNode.DeepEquals(shippedBefore, published)) return new(result.ToJsonString(), []);
            if (DefinitionSections.Head(kind, key, result) is not { } head || head.Kind != kind || head.Key != key) return null;
            if (DefinitionSections.Replace(kind, result, head, (JsonObject)published.DeepClone()) is not null) return null;
            return new(result.ToJsonString(), [kind + " " + key]);
        }
        var mine = Units(kind, published);
        var kept = new List<string>();
        foreach (var unit in Customized(kind, shippedBefore, published, shippedNow))
        {
            var value = mine.GetValueOrDefault(unit)?.DeepClone();
            if (unit.IsHead)
            {
                var was = kind == "module" && shippedBefore is not null && DefinitionSections.IsSectioned(kind, shippedBefore) ? shippedBefore : null;
                TakeHead(kind, result, published, name => was is not null && JsonNode.DeepEquals(published[name], was[name]));   // SCRUM-766: a module that is only switched off still gets the product's settings
                if (additions && shippedBefore is not null && DefinitionSections.IsSectioned(kind, shippedBefore)) TakeAdditions(kind, result, shippedBefore, shippedNow);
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
            if (held is not null) ModelSections.Unfold(result, held, unit.Key);   // SCRUM-1328: the customer's member stands beside the product's other ones, not beside an entry that gives it too
            if (held == "page" && value?["payload"]?["details"] is not null) TakeOut(result, held, unit.Key + PageDetails.Suffix);   // the customer's page holds its details page itself
            if (result[unit.Section] is not JsonObject target)
            {
                if (value is null) continue;
                result[unit.Section] = target = new JsonObject();
            }
            if (value is null) target.Remove(unit.Key);
            else target[unit.Key] = value;
            if (target.Count == 0) result.Remove(unit.Section);
            if (value is not null) TakePlatformFields(kind, unit, result, shippedNow);
            kept.Add((held ?? ModelArrangements.KindOf(result, unit.Section, unit.Key)) + " " + unit.Key);
        }
        return new(result.ToJsonString(), kept);
    }

    /// <summary>Takes a definition out of its container, wherever it stands.</summary>
    private static void TakeOut(JsonObject container, string kind, string key)
    {
        if (kind == DefinitionSections.Screen) return;   // SCRUM-1424: a screen stands in its entry only
        ModelSections.Unfold(container, kind, key);
        var section = DefinitionSections.MemberSection(kind);
        if (container[section] is JsonObject members && members.Remove(key) && members.Count == 0) container.Remove(section);
    }

    /// <summary>The head of <paramref name="from"/> (every section that is no member, entry or menu) in place of the one of <paramref name="target"/>, but for the sections <paramref name="keep"/> names.</summary>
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
        JsonObject HeadOf(JsonObject from) => new(from.Where(p => !IsMemberSection(kind, p.Key) && !IsWholeSection(kind, p.Key) && !ModelSections.Is(kind, p.Key))
            .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        var head = HeadOf(target);
        DefinitionAdditions.Take(head, HeadOf(before), HeadOf(now));
        foreach (var (name, value) in head) target[name] = value?.DeepClone();
    }

    /// <summary>SCRUM-515: the product's platform fields reach a form the customer changed, whether it stands as a member or as an entry of the section <c>form</c>.</summary>
    private static void TakePlatformFields(string kind, Unit unit, JsonObject result, JsonObject shippedNow)
    {
        if (!IsForm(unit) || FormsOf(kind, result).GetValueOrDefault(unit.Key) is not { } mine || FormsOf(kind, shippedNow).GetValueOrDefault(unit.Key) is not { } shipped) return;
        if (FormOwnership.Merge(mine.PayloadJson, shipped.PayloadJson) is { Ok: true, MergedJson: { } merged } && !SameJson(merged, mine.PayloadJson))
            DefinitionSections.Replace(kind, result, mine, (JsonObject)JsonNode.Parse(merged)!);
    }

    private static bool IsForm(Unit unit) => unit.Section is "forms" or ModelSections.Form;

    /// <summary>
    /// SCRUM-1317: the conflicts (<see cref="FormOwnership.Merge"/>) that stop the product upgrade of a customized container: those of every form member the customer changed and the product
    /// changes now, by the form's old key. A form the customer did not change is the product's, and one the product ships as before gets no update, so neither can conflict. None when a
    /// version is not sectioned (a flat row is the head, which holds no form).
    /// </summary>
    public static IReadOnlyList<(string? AppKey, string Form, OwnershipConflict Conflict)> OwnershipConflicts(string kind, JsonObject? shippedBefore, JsonObject published, JsonObject shippedNow)
    {
        var found = new List<(string?, string, OwnershipConflict)>();
        if (!DefinitionSections.IsContainerKind(kind) || !DefinitionSections.IsSectioned(kind, published) || !DefinitionSections.IsSectioned(kind, shippedNow)) return found;
        var before = shippedBefore is not null && DefinitionSections.IsSectioned(kind, shippedBefore) ? FormsOf(kind, shippedBefore) : null;
        var (mine, now) = (FormsOf(kind, published), FormsOf(kind, shippedNow));
        foreach (var key in Customized(kind, shippedBefore, published, shippedNow).Where(IsForm).Select(u => u.Key).Distinct())
        {
            if (mine.GetValueOrDefault(key) is not { } customer || now.GetValueOrDefault(key) is not { } shipped) continue;
            if (before is not null && SameJson(before.GetValueOrDefault(key)?.PayloadJson, shipped.PayloadJson)) continue;
            found.AddRange(FormOwnership.Merge(customer.PayloadJson, shipped.PayloadJson).Conflicts.Select(c => (customer.AppKey, key, c)));
        }
        return found;
    }

    /// <summary>
    /// SCRUM-1315: the findings of a sectioned container, checked as the loader checks its file: its sections, then every definition it gives by its old kind, each problem at its place in the
    /// container. Null when the payload is not a sectioned container (its kind's own check is the one to ask). SCRUM-1317: the store (validate, publish, ship) and the definition editor ask it.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError>? ContainerErrors(string kind, string payloadJson, IReadOnlyDictionary<string, IDefinitionKind> kinds, DefinitionLimits limits)
    {
        if (Sectioned(kind, payloadJson) is not { } payload) return null;
        var container = DefinitionSections.Expand(kind, "", payload);
        var errors = container.Problems.ToList();
        foreach (var held in container.Definitions)
        {
            if (!kinds.TryGetValue(held.Kind, out var handler)) { errors.Add(new(held.Pointer, "unknown-kind", "Def_Err_UnknownKind", $"'{held.Kind}' is not a registered definition kind.")); continue; }
            if (Encoding.UTF8.GetByteCount(held.PayloadJson) > limits.MaxPayloadBytes) { errors.Add(new(held.Pointer, "too-large", "Def_Err_TooLarge", $"The payload is larger than {limits.MaxPayloadBytes} bytes.")); continue; }
            errors.AddRange(handler.Validate(held.PayloadJson, limits).Select(e => e with { Pointer = held.At(e.Pointer) }));
        }
        return errors;
    }

    /// <summary>
    /// SCRUM-1262: the findings of the keyed checks (<see cref="IDefinitionKeyedCheck"/>) on a payload; SCRUM-1315: a container's are those of every definition it gives, each at its place.
    /// SCRUM-1317: the store and the definition editor ask it.
    /// </summary>
    public static async Task<IReadOnlyList<DefinitionFieldError>> KeyedErrorsAsync(string appKey, string kind, string key, string payloadJson, IReadOnlyCollection<IDefinitionKeyedCheck> checks, CancellationToken ct)
    {
        var found = new List<DefinitionFieldError>();
        if (Sectioned(kind, payloadJson) is { } container)
        {
            foreach (var held in DefinitionSections.Expand(kind, key, container).Definitions)
                foreach (var check in checks.Where(c => c.Kind == held.Kind))
                    found.AddRange((await check.CheckAsync(held.AppKey ?? appKey, held.Key, held.PayloadJson, ct)).Select(e => e with { Pointer = held.At(e.Pointer) }));
            return found;
        }
        foreach (var check in checks.Where(c => c.Kind == kind))
            found.AddRange(await check.CheckAsync(appKey, key, payloadJson, ct));
        return found;
    }

    /// <summary>
    /// SCRUM-1316: the references of a payload of <paramref name="kind"/>: a sectioned container's are those of every definition it gives, each by its old kind's handler; any other payload's
    /// are its kind's. A kind with no handler gives none.
    /// </summary>
    public static IReadOnlyList<DefinitionRef> References(string kind, string payloadJson, IReadOnlyDictionary<string, IDefinitionKind> kinds)
    {
        if (Sectioned(kind, payloadJson) is not { } container)
            return kinds.TryGetValue(kind, out var handler) ? handler.References(payloadJson).Distinct().ToList() : [];
        return DefinitionSections.Expand(kind, "", container).Definitions.Where(d => kinds.ContainsKey(d.Kind))
            .SelectMany(d => kinds[d.Kind].References(d.PayloadJson)).Distinct().ToList();
    }

    /// <summary>
    /// SCRUM-1316: the compatibility findings (<see cref="DefinitionCompatibility.Analyze"/>) between two payloads of <paramref name="kind"/>: for two sectioned containers, each definition the
    /// new one gives against the same old (kind, key) of the old one, its paths under the member's place; otherwise the two payloads as they are.
    /// </summary>
    public static IReadOnlyList<ImpactItem> Compatibility(string kind, string key, string fromJson, string toJson)
    {
        if (Sectioned(kind, fromJson) is not { } from || Sectioned(kind, toJson) is not { } to) return DefinitionCompatibility.Analyze(kind, fromJson, toJson);
        var before = DefinitionSections.Expand(kind, key, from).Definitions.GroupBy(d => (d.Kind, d.Key)).ToDictionary(g => g.Key, g => g.First());
        var items = new List<ImpactItem>();
        foreach (var now in DefinitionSections.Expand(kind, key, to).Definitions)
            if (before.TryGetValue((now.Kind, now.Key), out var old))
                items.AddRange(DefinitionCompatibility.Analyze(now.Kind, old.PayloadJson, now.PayloadJson).Select(i => i with { Path = now.At(i.Path) }));
        return items;
    }

    /// <summary>
    /// SCRUM-767: the definitions (by old kind and key) that differ between two payloads of one row: changed, added (<c>Before</c> null) or removed (<c>After</c> null); an envelope text of a member
    /// counts too. A flat document over a container that is its own head goes into that head when it is published (the members stay), so only the head is compared; over any other container it has no
    /// place, so everything the container gives counts as removed. Nothing published (<paramref name="fromJson"/> null): everything the payload gives is added.
    /// </summary>
    public static IReadOnlyList<ChangedDefinition> Changed(string kind, string key, string? fromJson, string toJson)
    {
        var after = Given(kind, key, toJson);
        var before = fromJson is null ? new() : Given(kind, key, fromJson);
        if (fromJson is not null && before.ContainsKey((kind, key)) && Sectioned(kind, fromJson) is not null && Sectioned(kind, toJson) is null)
            foreach (var member in before.Keys.Where(k => k != (kind, key)).ToList()) before.Remove(member);
        return before.Keys.Union(after.Keys)
            .Select(id => new ChangedDefinition(id.Kind, id.Key, before.GetValueOrDefault(id), after.GetValueOrDefault(id)))
            .Where(c => !Same(c.Before, c.After)).ToList();
    }

    /// <summary>
    /// SCRUM-767: the container <paramref name="currentJson"/> with only the definition (<paramref name="kind"/>, <paramref name="key"/>) as <paramref name="sourceJson"/>, another payload of the same
    /// container, holds it: a member's whole entry (its payload, title, description and version), or the head's sections. Everything else stays as it is, so a discard, a rollback or a reset of one
    /// form changes only that form, as before the containers. Null when one of them is not sectioned or the source does not hold the definition.
    /// </summary>
    public static string? WithMember(string containerKind, string containerKey, string currentJson, string sourceJson, string kind, string key)
    {
        if (Sectioned(containerKind, currentJson) is not { } current || Sectioned(containerKind, sourceJson) is not { } source) return null;
        if (DefinitionSections.Locate(containerKind, containerKey, source, kind, key) is not { } held) return null;
        if (held.Own)
        {
            TakeHead(containerKind, current, source, _ => false);
            return current.ToJsonString();
        }
        if (MenuSection.Holds(held))   // SCRUM-1250: a menu is the whole section
        {
            current[MenuSection.Name] = source[MenuSection.Name]!.DeepClone();
            return current.ToJsonString();
        }
        var parts = DefinitionSections.Parts(held.Pointer);   // its section and its entry there
        if (!held.Made) ModelSections.Unfold(current, kind, key);
        else if (current[parts[0]]?[parts[1]] is null || ModelArrangements.Is(source, held.Pointer))   // SCRUM-1328: a definition a readable entry gives comes back with the whole entry, in place of the members an edit wrote for it
            foreach (var given in DefinitionSections.Expand(containerKind, containerKey, source).Definitions.Where(d => d.Pointer == held.Pointer))
                TakeOut(current, given.Kind, given.Key);
        if (current[parts[0]] is not JsonObject target) current[parts[0]] = target = new JsonObject();
        target[parts[1]] = ((JsonObject)source[parts[0]]!)[parts[1]]!.DeepClone();
        return current.ToJsonString();
    }

    /// <summary>SCRUM-767: the definitions the published payload gives and the new one does not (<see cref="Changed"/>).</summary>
    public static IReadOnlyList<SectionedDefinition> Removed(string kind, string key, string fromJson, string toJson)
        => Changed(kind, key, fromJson, toJson).Where(c => c.After is null).Select(c => c.Before!).ToList();

    private static Dictionary<(string Kind, string Key), SectionedDefinition> Given(string kind, string key, string payloadJson)
        => Sectioned(kind, payloadJson) is { } container
            ? DefinitionSections.Expand(kind, key, container).Definitions.GroupBy(d => (d.Kind, d.Key)).ToDictionary(g => g.Key, g => g.First())
            : new() { [(kind, key)] = new SectionedDefinition(kind, key, payloadJson, null, null, null, "") };

    /// <summary>SCRUM-1223: gives a definition the container holds its own title and description. Its head takes those of the container, and a menu has none.</summary>
    public static void Retitle(JsonObject container, SectionedDefinition held, string titleJson, string? descriptionJson)
    {
        if (held.Own || MenuSection.Holds(held) || JsonNode.Parse(titleJson) is not JsonObject title) return;
        if (container[held.Pointer.Split('/')[1]]?[held.Key] is not JsonObject entry) return;
        entry["title"] = title;
        if (descriptionJson is null) entry.Remove("description");
        else entry["description"] = JsonNode.Parse(descriptionJson);
    }

    private static bool Same(SectionedDefinition? a, SectionedDefinition? b)
        => a is not null && b is not null && a.Version == b.Version && a.AppKey == b.AppKey && SameJson(a.PayloadJson, b.PayloadJson) && SameJson(a.TitleJson, b.TitleJson) && SameJson(a.DescriptionJson, b.DescriptionJson);

    /// <summary>True when two JSON texts say the same, whatever their spelling.</summary>
    public static bool SameJson(string? a, string? b)
    {
        if (a == b) return true;
        if (a is null || b is null) return false;
        try { return JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b)); }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>
    /// SCRUM-767: the platform fields (<see cref="FormOwnership.Protect"/>, SCRUM-515) of every form of a container, as before the containers: each form of <paramref name="payloadJson"/> against
    /// the same form of the shipped container, at its place; a form the product does not ship in it may not declare a platform field, and a shipped form with platform fields may not be taken out.
    /// None when the payload is not sectioned (a flat document is the head, which holds no form).
    /// </summary>
    /// <param name="shippedJson">The shipped container; null for a container of the customer's own, where only <paramref name="elsewhere"/> is protected.</param>
    /// <param name="elsewhere">The shipped documents, by form key, of the forms the product ships in another place: a form that moved keeps its platform fields.</param>
    public static IReadOnlyList<DefinitionFieldError> OwnershipErrors(string kind, string? shippedJson, string payloadJson, IReadOnlyDictionary<string, string>? elsewhere = null)
    {
        if (Sectioned(kind, payloadJson) is not { } edited) return [];
        var shipped = shippedJson is null ? new() : FormsIn(kind, shippedJson);
        var mine = FormsOf(kind, edited);
        var errors = new List<DefinitionFieldError>();
        foreach (var (key, form) in mine)
            if ((shipped.GetValueOrDefault(key)?.PayloadJson ?? elsewhere?.GetValueOrDefault(key) ?? (shippedJson is null ? null : "{}")) is { } product)
                errors.AddRange(FormOwnership.Protect(product, form.PayloadJson).Select(e => e with { Pointer = form.At(e.Pointer) }));
        foreach (var (key, form) in shipped.Where(f => !mine.ContainsKey(f.Key)))
            errors.AddRange(FormOwnership.Protect(form.PayloadJson, "{}").Select(e => e with { Pointer = EntryOf(form) }));
        return errors;
    }

    /// <summary>The place of a member's entry in its container (its pointer without <c>/payload</c>); the head's is its section.</summary>
    public static string EntryOf(SectionedDefinition held, string containerKind = "")
        => held.Own ? "/" + containerKind : MenuSection.Holds(held) ? MenuSection.Place : held.Made ? held.Pointer : held.Pointer[..held.Pointer.LastIndexOf('/')];

    /// <summary>SCRUM-767: the forms a payload holds, by old key; none when it is not a sectioned container.</summary>
    public static Dictionary<string, SectionedDefinition> FormsIn(string kind, string payloadJson) => Sectioned(kind, payloadJson) is { } container ? FormsOf(kind, container) : new();

    private static Dictionary<string, SectionedDefinition> FormsOf(string kind, JsonObject container)
        => DefinitionSections.Expand(kind, "", container).Definitions.Where(d => d.Kind == "form").DistinctBy(d => d.Key).ToDictionary(d => d.Key, StringComparer.Ordinal);

    private static JsonObject? Sectioned(string kind, string payloadJson)
    {
        if (!DefinitionSections.IsContainerKind(kind)) return null;
        try { return JsonNode.Parse(payloadJson) is JsonObject payload && DefinitionSections.IsSectioned(kind, payload) ? payload : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>SCRUM-1250: a section that is one definition as a whole (a menu), neither a member section nor part of the head.</summary>
    private static bool IsWholeSection(string kind, string name) => name == MenuSection.Name && MenuSection.In(kind);

    private static bool IsMemberSection(string kind, string name) => DefinitionSections.Contained.ContainsKey(name) && DefinitionSections.Sections.TryGetValue(kind, out var s) && s.Contains(name);
}
