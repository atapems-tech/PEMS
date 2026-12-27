using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One definition a sectioned container gives: an old definition it holds (a page, a form, ...) or its own head given back as the old document.</summary>
/// <param name="Kind">The kind the engines ask for (page, form, data-source, ..., record-type, model, workflow, screen, module).</param>
/// <param name="Key">The key the engines ask for: the old key (a held definition's, or the head's <c>origin.key</c>).</param>
/// <param name="TitleJson">The definition's own title; null when it has none, as the head: then it has that of the container (<see cref="TextsIn"/>).</param>
/// <param name="Version">The held definition's own version; null for the container's version.</param>
/// <param name="Pointer">Where the payload is inside the container's payload (a JSON Pointer), for the problems of its check; empty for the head.</param>
/// <param name="AppKey">The held definition's own appKey when it differs from the container's; null otherwise.</param>
public sealed record SectionedDefinition(string Kind, string Key, string PayloadJson, string? TitleJson, string? DescriptionJson, int? Version, string Pointer, string? AppKey = null)
{
    /// <summary>True for the container's own head, false for an old definition it holds.</summary>
    public bool Own => Pointer.Length == 0;

    /// <summary>SCRUM-1328: true for a definition an entry of a readable section gives (<see cref="ModelSections"/>, <see cref="ModelImportSection"/>): its place is the whole entry, its document is made.</summary>
    public bool Made => !Own && !MenuSection.Holds(this) && DefinitionSections.Parts(Pointer).Count == 2;

    /// <summary>
    /// SCRUM-1443: the title and the description with those of the container where the definition says none: the head and a page have both texts of the container, any other definition is described by
    /// its title. A menu has no texts of its own to describe.
    /// </summary>
    public (string? Title, string? Description) TextsIn(string? title, string? description)
        => TitleJson is not null || MenuSection.Holds(this) ? (TitleJson ?? title, DescriptionJson) : (title, DescriptionJson ?? (Own || Kind == "page" ? description : title));

    /// <summary>The definition as an entry of a member section.</summary>
    public JsonObject Entry()
    {
        var entry = new JsonObject { ["version"] = Version ?? 1 };
        if (TitleJson is not null) entry["title"] = JsonNode.Parse(TitleJson);
        if (DescriptionJson is not null) entry["description"] = JsonNode.Parse(DescriptionJson);
        if (AppKey is not null) entry["appKey"] = AppKey;
        entry["payload"] = JsonNode.Parse(PayloadJson);
        return entry;
    }

    /// <summary>The place in the container of a pointer into this definition's document (a menu section is written in another shape, so its pointers are translated: <see cref="MenuSection"/>).</summary>
    public string At(string pointer) => MenuSection.Holds(this) ? MenuSection.ToSection(this, pointer) : Made ? Pointer : Pointer + pointer;

    /// <summary>The reverse of <see cref="At"/>: the pointer into this definition's document of a place in the container at or under <see cref="Pointer"/>.</summary>
    public string Inside(string place) => MenuSection.Holds(this) ? MenuSection.ToItems(this, place) : Made ? "" : place[Pointer.Length..];
}

/// <summary>SCRUM-1250 (N5): a place of a container that nothing reads (<see cref="DefinitionSections.Unread"/>): a whole section, or an unknown property inside a read one.</summary>
public sealed record UnreadPlace(string Pointer, string Name, bool Section);

/// <summary>What <see cref="DefinitionSections.Expand"/> found in one container: the definitions it gives, and what is wrong with its sections.</summary>
public sealed record SectionedContainer(string Kind, string Key, IReadOnlyList<SectionedDefinition> Definitions, IReadOnlyList<DefinitionFieldError> Problems);

/// <summary>
/// SCRUM-1313 (four kinds, sectioned; docs/guidelines/14-four-kinds-structure.md, the converter tools/unify/convert.py): every definition file is one of four containers, <c>model</c>,
/// <c>flow</c>, <c>screen</c> or <c>module</c>, whose <c>payload</c> is a set of named sections. This is the one place that reads them, pure (no I/O), by the converter's own rule
/// (its <c>unpack</c>): a container gives (a) the old definitions its member sections hold, each keyed by its old key with its document unchanged (<see cref="Contained"/>), and
/// (b) its head: the old document it was made from, given back from the sections by <c>origin</c> (<c>kind</c>, <c>key</c>, <c>props</c>) and the mapping table <see cref="Heads"/>
/// (a model, a record type under its old key, a workflow, a screen, a module), which the engines already read, and (c) for a module its <c>menu</c> section as the menu definition
/// <c>{module}-menu</c> (<see cref="MenuSection"/>). Every section is optional: a missing one is the default. Nothing is
/// improved here: the move is mechanical, so every old address (/p, /f, /d, /a, menus, grants, history by kind and key) keeps working.
/// </summary>
public static class DefinitionSections
{
    public const string Model = "model", Flow = "flow", Screen = "screen", Module = "module";

    /// <summary>The four container kinds (the folder names of the shipped package).</summary>
    public static readonly IReadOnlyList<string> ContainerKinds = [Model, Flow, Screen, Module];

    /// <summary>The member sections and the old kind each holds (MEMBER_KIND of the converter).</summary>
    public static readonly IReadOnlyDictionary<string, string> Contained = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["pages"] = "page", ["forms"] = "form", ["sources"] = "data-source", ["actions"] = "action",
        ["permissions"] = "permission-set", ["routes"] = "route", ["seed"] = "reference-data", ["components"] = "component",
    };

    /// <summary>The sections of each container kind (SECTION_ORDER of the converter); the ones no row of <see cref="Heads"/> reads are reserved, accepted and not read yet.</summary>
    /// <remarks>SCRUM-1358: the names and their order are the catalog's (<see cref="DefinitionCatalog.Sections"/>, the document <c>definition-catalog.json</c>), the one place the definition editor
    /// also reads: a new section is written there, with its description, and nowhere else.</remarks>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Sections = DefinitionCatalog.Sections;

    /// <summary>
    /// The mapping table (HEAD_MAP of the converter): old kind, then old payload property to (section, property in the section; null = the whole section). A screen has no rows: every
    /// property of its <c>screen</c> section is the old screen's. A new row goes here, into HEAD_MAP and into chapter 14 in the same commit.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string Section, string? Property)>?> Heads =
        new Dictionary<string, IReadOnlyDictionary<string, (string Section, string? Property)>?>(StringComparer.Ordinal)
        {
            ["record-type"] = Rows(("titleField", "model", "titleField"), ("fields", "fields", null), ("permissions", "access", "permissions"), ("listPage", "list", "page"),
                ("unique", "rules", "unique"), ("rules", "rules", "validation"), ("rowAccess", "access", "rowAccess"), ("defaults", "defaults", null), ("reminders", "reminders", null),
                ("search", "search", null)),
            ["model"] = Rows(("titleField", "model", "titleField"), ("legacy", "model", "legacy"), ("workflow", "model", "workflow"), ("system", "model", "system"), ("fields", "fields", null),
                ("indexes", "storage", "indexes"), ("unique", "rules", "unique"), ("rules", "rules", "validation"), ("rowAccess", "access", "rowAccess"), ("rights", "access", "rights"),
                ("adopt", "storage", "adopt"),   // SCRUM-1323: an adopted EF table (storage.adopt, F1 of the fast waves)
                ("changed", "storage", "changed"),   // SCRUM-1418: the fields whose type changed after they were published (storage.changed, FieldChange)
                ("singleton", "model", "singleton"), ("reminders", "reminders", null), ("search", "search", null), ("index", "index", null),   // SCRUM-1250 (wave 2f): the knowledge-base entry of a record
                ("everyone", "access", "everyone"), ("derivedOff", "access", "derivedOff"), ("derived", "access", "derived"), ("grants", "access", "grants"), ("fixed", "access", "fixed"),   // SCRUM-1250 (E11, E6, E6c of the MOC pilot)
                ("permissions", "access", "permissions"), ("listPage", "list", "page"),   // SCRUM-1420: the permissions the model names itself, and its list
                ("gates", "access", "gates"), ("conditions", "access", "conditions"),   // SCRUM-1250 (wave 2, P19): the named row gates
                ("phaseAccess", "access", "phaseAccess"),   // SCRUM-1250 (ERP round 1): what each phase of a record lets a user do with its parts
                ("detailPage", "detail", "page"),   // SCRUM-1250 (T3): detail.page
                ("attachments", "storage", "attachments"),   // SCRUM-1250 (E7): the files of a record (storage.attachments, ModelAttachments)
                ("follows", "storage", "follows"),   // SCRUM-1130: a row for every row of a platform table (storage.follows, RecordFollows)
                ("persons", "storage", "persons"),   // SCRUM-1415: the rows name responsible persons (storage.persons, PersonSources)
                ("link", "link", null), ("palette", "palette", null)),   // SCRUM-1250 (wave 3, E6): the page of a record by document type and the palette actions (ModelLinks)
            ["workflow"] = Rows(("module", "flow", "module"), ("context", "flow", "context"), ("name", "flow", "name"), ("description", "flow", "description"), ("slug", "flow", "slug"),
                ("model", "flow", "model"), ("of", "flow", "of"), ("start", "flow", "start"), ("stages", "statuses", null), ("statuses", "statuses", null), ("transitions", "transitions", null), ("legacy", "legacy", null), ("timers", "timers", null), ("rows", "rows", null),
                ("facts", "facts", null),   // SCRUM-1069: the values the flow reads besides the record's own fields
                ("contract", "flow", "contract")),   // SCRUM-766: what the module's definitions rely on in the workflow (PemsWorkflowContracts)
            ["screen"] = null,
            ["module"] = Rows(("enabled", "module", "enabled"), ("enabledFrom", "module", "enabledFrom"), ("order", "module", "order"), ("license", "module", "license"), ("settings", "settings", null)),   // SCRUM-1250 (wave 2f): the shell reads the settings groups (ModuleSettings)
        };

    /// <summary>The member section that holds the definitions of an old kind.</summary>
    public static string MemberSection(string oldKind) => Contained.First(c => c.Value == oldKind).Key;

    /// <summary>The place of an entry of a section (a JSON Pointer), and back: the names of a pointer.</summary>
    public static string PlaceOf(string section, string key) => "/" + section + "/" + Escape(key);

    /// <summary>The names a pointer goes through, unescaped.</summary>
    public static IReadOnlyList<string> Parts(string pointer) => pointer.Length == 0 ? [] : pointer.Split('/').Skip(1).Select(Unescape).ToList();

    // the head's old kind when it has no origin (a container written after the conversion): the container kind's own
    public static readonly IReadOnlyDictionary<string, string> DefaultOrigin = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Model] = "model", [Flow] = "workflow", [Screen] = "screen", [Module] = "module",
    };

    // what the converter puts in a head section besides the old document (never an old payload property)
    private static readonly HashSet<string> HeadOwn = new(StringComparer.Ordinal) { "module", "slug", "origin", "replaces" };

    // today's flat model properties (ModelDefinitionKind): a model payload with anything else, or with rules as an object, is sectioned
    private static readonly HashSet<string> FlatModel = new(StringComparer.Ordinal) { "$schema", "fields", "indexes", "changed", "titleField", "workflow", "rules", "search", "reminders", "index", "rowAccess", "legacy", "unique", "adopt", "singleton", "rights", "system", "everyone", "derivedOff", "derived", "grants", "fixed", "detailPage", "attachments", "gates", "conditions", "follows", "persons", "phaseAccess", "link", "palette", "permissions", "listPage" };

    private static readonly string[] MemberProperties = ["version", "title", "description", "payload", "appKey"];

    private static IReadOnlyDictionary<string, (string, string?)> Rows(params (string Old, string Section, string? Property)[] rows)
        => rows.ToDictionary(r => r.Old, r => (r.Section, r.Property), StringComparer.Ordinal);

    /// <summary>True for the four container kinds.</summary>
    public static bool IsContainerKind(string? kind) => kind is Model or Flow or Screen or Module;

    /// <summary>
    /// True when <paramref name="payload"/> of a container kind is sectioned. A <c>flow</c> always is; a model, screen or module of today's flat shape is not (old kind folders stay
    /// accepted while the files move), so it is read as it is.
    /// </summary>
    public static bool IsSectioned(string kind, JsonObject payload) => kind switch
    {
        Flow => true,
        Model => payload["rules"] is JsonObject || payload.Any(p => !FlatModel.Contains(p.Key)),
        Screen => payload.ContainsKey(Screen) || payload.Any(p => Contained.ContainsKey(p.Key)),
        Module => payload.Any(p => p.Key != "settings" && Sections[Module].Contains(p.Key)),   // SCRUM-1250 (wave 2f): a flat head { enabled, settings } is not a sectioned container
        _ => false,
    };

    /// <summary>
    /// Every definition the container gives: its head (if it has one) and the old definitions its member sections hold, in section order. The payloads are not checked here; the loader
    /// runs the old kind's check on each (<see cref="SectionedDefinition.Pointer"/> says where). <see cref="SectionedContainer.Problems"/> lists what is wrong with the sections.
    /// </summary>
    public static SectionedContainer Expand(string kind, string key, JsonObject payload)
    {
        var problems = new List<DefinitionFieldError>();
        var found = new List<SectionedDefinition>();
        if (!IsContainerKind(kind)) { problems.Add(new("", "unknown-kind", "Def_Err_Type", $"'{kind}' is not a container kind (model, flow, screen, module).")); return new(kind, key, found, problems); }
        payload = GrantShapes.Whole(StepShapes.Whole(OldWords.Read(payload)));   // SCRUM-1444, SCRUM-1446: the steps and the grants that are written short
        foreach (var (name, _) in payload)
            if (name != "$schema" && !Sections[kind].Contains(name))
                problems.Add(new("/" + name, "unknown-section", "Def_Err_UnknownProperty", $"'{name}' is not a section of a {kind}."));
        if (Head(kind, key, payload, problems) is { } own) found.Add(own);
        if (MenuSection.Read(kind, key, payload, problems) is { } menu) found.Add(menu);
        if (kind == Model && Sections[Model].Contains(ModelImportSection.Name)) found.AddRange(ModelImportSection.Read(key, payload, problems));   // SCRUM-1250 (E1): the staged import's six actions
        found.AddRange(ModelArrangements.Read(payload, problems));   // SCRUM-1328, SCRUM-1424: the pages, forms, screens, sources and actions of list, detail, views and form; SCRUM-1429: the short members
        foreach (var (section, oldKind) in Contained)
        {
            if (!Sections[kind].Contains(section) || payload[section] is not { } node) continue;
            if (node is not JsonObject entries) { problems.Add(new("/" + section, "wrong-type", "Def_Err_Type", $"{section} maps an old key to {{ version, title, description, payload }}.")); continue; }
            foreach (var (oldKey, value) in entries)
            {
                var at = PlaceOf(section, oldKey);
                if (string.IsNullOrWhiteSpace(oldKey)) { problems.Add(new(at, "invalid-key", "Def_Err_Key", "An old key is not empty.")); continue; }
                if (ModelSections.IsShort(section, value)) continue;   // SCRUM-1429: read by ModelSections
                if (value is not JsonObject entry || entry["payload"] is not JsonObject held) { problems.Add(new(at, "wrong-type", "Def_Err_Type", "A held definition is { version, title, description, payload } with its old payload unchanged.")); continue; }
                if (entry["title"] is not (null or JsonObject)) { problems.Add(new(at + "/title", "required", "Def_Err_Required", "title is a text in fa and en; without it the definition has the title of its container.")); continue; }
                foreach (var extra in entry.Select(p => p.Key).Where(p => !MemberProperties.Contains(p)))
                    problems.Add(new(at + "/" + extra, "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of a held definition."));
                int? version = entry["version"] is null ? null : entry["version"] is JsonValue vv && vv.TryGetValue<int>(out var n) && n > 0 ? n : -1;
                if (version == -1) { problems.Add(new(at + "/version", "wrong-type", "Def_Err_Type", "version is a whole number above 0.")); continue; }
                var appKey = entry["appKey"] is null ? null : Str(entry["appKey"]);
                if (entry["appKey"] is not null && appKey is null) { problems.Add(new(at + "/appKey", "wrong-type", "Def_Err_Type", "appKey is text.")); continue; }
                found.Add(new(oldKind, oldKey, held.ToJsonString(), entry["title"]?.ToJsonString(), entry["description"]?.ToJsonString(), version, at + "/payload", appKey));
            }
        }
        foreach (var twice in found.Where(d => !d.Own).GroupBy(d => (d.Kind, d.Key, d.AppKey)).Where(g => g.Count() > 1))
            problems.Add(new(twice.Last().Pointer, "duplicate-key", "Def_Err_Duplicate", $"The {twice.Key.Kind} '{twice.Key.Key}' stands twice in this {kind}."));
        return new(kind, key, found, problems);
    }

    /// <summary>
    /// The container's head: the old document it was made from (<c>origin.kind</c> under <c>origin.key</c>), its payload given back from the sections: each name of <c>origin.props</c> in
    /// its order, then any other row of <see cref="Heads"/> a later step filled. What the converter added (<c>module</c>, <c>slug</c>, <c>origin</c>, a record type's <c>model.legacy</c>, a
    /// record workflow's <c>legacy</c>) is not part of it. Null when the container has none: a screen headed by a page (the page is in <c>pages</c>), the module <c>core</c>, a container
    /// without its head section. A container without <c>origin</c> (written after the conversion) is its own kind's document under its key, when its sections give any property.
    /// </summary>
    public static SectionedDefinition? Head(string kind, string key, JsonObject payload, ICollection<DefinitionFieldError>? problems = null)
    {
        problems ??= new List<DefinitionFieldError>();
        if (!IsContainerKind(kind) || payload[kind] is null) return null;
        if (payload[kind] is not JsonObject head) { problems.Add(new("/" + kind, "wrong-type", "Def_Err_Type", $"{kind} is an object.")); return null; }

        string oldKind, oldKey;
        List<string>? props = null;
        if (head["origin"] is null) (oldKind, oldKey) = (DefaultOrigin[kind], key);
        else
        {
            var origin = head["origin"] as JsonObject;
            var k = Str(origin?["kind"]);
            if (k == "page") return null;   // a page heads its own screen: the page itself is in pages
            var ok = Str(origin?["key"]);
            if (k is null || ok is null || !Heads.ContainsKey(k) || origin!["props"] is not JsonArray list || list.Any(p => Str(p) is null))
            {
                problems.Add(new("/" + kind + "/origin", "wrong-type", "Def_Err_Type", "origin is { kind, key, props }: the old kind (record-type, model, workflow, screen, module or page), its old key and its payload's property names."));
                return null;
            }
            (oldKind, oldKey, props) = (k, ok, list.Select(p => Str(p)!).ToList());
        }

        var rows = Heads[oldKind];
        var flat = new JsonObject();
        var used = new HashSet<(string, string?)>();   // a place read once (a workflow's stages and statuses are both the section statuses)
        bool Take(string prop)
        {
            if (flat.ContainsKey(prop)) return true;
            JsonNode? value;
            if (rows is null) value = HeadOwn.Contains(prop) ? null : head[prop];
            else if (!rows.TryGetValue(prop, out var row)) return false;
            else if (!used.Add(row)) return true;
            else if (row.Property is not null && payload[row.Section] is not (null or JsonObject))   // read as nothing, its content would be lost without a word
            {
                if (problems.All(p => p.Pointer != "/" + row.Section)) problems.Add(new("/" + row.Section, "wrong-type", "Def_Err_Type", $"{row.Section} is an object: {prop} is its property {row.Property}."));
                return true;
            }
            else value = row.Property is null ? payload[row.Section] : (payload[row.Section] as JsonObject)?[row.Property];
            if (value is not null) flat[prop] = value.DeepClone();
            if (prop == "fields" && kind == Model) StandardTexts.WriteOut(flat[prop]);
            if (prop == "adopt") AdoptedColumns.WriteOut(flat[prop] as JsonObject, payload["fields"]);
            return true;
        }
        foreach (var prop in props ?? new List<string>())
            if (!Take(prop)) problems.Add(new("/" + kind + "/origin/props", "unknown-property", "Def_Err_UnknownProperty", $"'{prop}' has no section for a {oldKind} (the mapping table of chapter 14)."));
        if (rows is null)
            foreach (var (prop, _) in head) Take(prop);
        else
            foreach (var (prop, row) in rows)
                // a flow of a model written without an origin names its statuses "statuses"; "stages" is the word of the old record workflow for the same section
                if (!(prop == "stages" && props is null && head["model"] is not null) && !(row.Section == "legacy" && oldKind == "workflow" && props is not null && !props.Contains("legacy")))   // a record workflow's legacy is the converter's stage map
                    Take(prop);
        if (props is null && flat.Count == 0) return null;   // nothing in the sections (the module core: { slug } alone)
        return new(oldKind, oldKey, flat.ToJsonString(), null, null, null, "");
    }

    /// <summary>
    /// SCRUM-1250 (the generic "replaces" rule): a screen container may say in its head that it replaces old screens, <c>"screen": { "slug": "staged-import-review", "replaces": ["mdr-import-review", "other.old-slug"] }</c>.
    /// An entry is the slug of a screen of the same module or <c>module.slug</c>; the result is the (kind, key) rows the old screens were stored under: the screen container <c>module.slug</c> and the page of the
    /// slug. The seeder archives them (<c>IDefinitionShipper.ArchiveReplacedAsync</c>); the old address is then answered by the route table. Nothing for a container that is not a screen or has no list.
    /// </summary>
    public static IReadOnlyList<(string Kind, string Key)> Replaced(string kind, string key, JsonObject payload)
    {
        var found = new List<(string, string)>();
        if (kind != Screen || payload[kind] is not JsonObject head || head["replaces"] is not JsonArray list) return found;
        var module = Str(head["module"]);
        foreach (var entry in list.Select(Str).Where(e => e is not null))
        {
            var (container, slug) = entry!.Contains('.', StringComparison.Ordinal) ? (entry, entry[(entry.IndexOf('.', StringComparison.Ordinal) + 1)..]) : (module is null ? entry : module + "." + entry, entry);
            if (container == key) continue;   // a screen never replaces itself
            found.Add((Screen, container));
            if (!found.Contains(("page", slug))) found.Add(("page", slug));
        }
        return found;
    }

    /// <summary>
    /// Claims (kind, key) for <paramref name="source"/> in <paramref name="owners"/>: false, with the other source, when another file or container already holds it (one owner per
    /// definition; the loader reports it as a start problem).
    /// </summary>
    public static bool Claim(IDictionary<(string Kind, string Key), string> owners, string kind, string key, string source, out string? other)
    {
        if (owners.TryGetValue((kind, key), out other) && other != source) return false;
        owners[(kind, key)] = source;
        other = null;
        return true;
    }

    /// <summary>The (kind, key) that two sources hold, each with both sources (the light test and the converter's self-check read the same rule as the loader).</summary>
    public static IReadOnlyList<(string Kind, string Key, string First, string Second)> Duplicates(IEnumerable<(string Source, string Kind, string Key)> items)
    {
        var owners = new Dictionary<(string Kind, string Key), string>();
        var duplicates = new List<(string, string, string, string)>();
        foreach (var (source, kind, key) in items)
            if (!Claim(owners, kind, key, source, out var other)) duplicates.Add((kind, key, other!, source));
        return duplicates;
    }

    /// <summary>
    /// SCRUM-1315: what a stored row of <paramref name="kind"/> serves as itself. A row of an old kind, or a container of today's flat shape, is its own payload; a sectioned container is not served
    /// as itself but by the definitions it gives, so it gives back its head when that head is the same kind and key (a model, a screen or a module kept under its old key), else null.
    /// </summary>
    public static string? FlatOf(string kind, string key, string payloadJson)
    {
        if (!IsContainerKind(kind)) return payloadJson;
        JsonObject? payload;
        try { payload = JsonNode.Parse(payloadJson) as JsonObject; }
        catch (System.Text.Json.JsonException) { return payloadJson; }
        if (payload is null || !IsSectioned(kind, payload)) return payloadJson;
        return Head(kind, key, payload) is { } head && head.Kind == kind && head.Key == key ? head.PayloadJson : null;
    }

    /// <summary>SCRUM-1315: true when a stored row is a sectioned container (served only by the definitions it gives, never as itself).</summary>
    public static bool IsStoredContainer(string kind, string payloadJson)
    {
        if (!IsContainerKind(kind)) return false;
        try { return JsonNode.Parse(payloadJson) is JsonObject payload && IsSectioned(kind, payload); }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>SCRUM-1315: the old definition (<paramref name="kind"/>, <paramref name="key"/>) the container holds (a member or its head), or null.</summary>
    public static SectionedDefinition? Locate(string containerKind, string containerKey, JsonObject payload, string kind, string key)
        => Expand(containerKind, containerKey, payload).Definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key);

    /// <summary>
    /// SCRUM-1315: puts the old document <paramref name="flat"/> back where <paramref name="held"/> came from, the reverse of <see cref="Expand"/>: a member's payload in its section (its version,
    /// title and description stay), or the head spread over the sections by the mapping table <see cref="Heads"/>, with <c>origin.props</c> following its property names. A property of the old
    /// document that a place no longer has is removed from it; what the converter added (<c>module</c>, <c>slug</c>, <c>origin</c>, a record type's <c>model.legacy</c>, a record workflow's
    /// <c>legacy</c>) stays. Answers the problem, or null. The old-key edit path uses it, so an edit of an old key lands in its container.
    /// </summary>
    public static string? Replace(string containerKind, JsonObject payload, SectionedDefinition held, JsonObject flat)
    {
        if (MenuSection.Holds(held)) return MenuSection.Replace(containerKind, held, payload, flat);
        if (!held.Own)
        {
            if (held.Made)   // SCRUM-1328: the edited document no longer follows from the entry
            {
                if (ModelArrangements.Unfold(payload, held) is { } entry) { entry[Screen] = flat.DeepClone(); return null; }   // SCRUM-1424: a screen stays in its entry
                ModelSections.Unfold(payload, held.Kind, held.Key);
            }
            if (payload[MemberSection(held.Kind)] is not JsonObject entries || entries[held.Key] is not JsonObject member)
                return $"The {held.Kind} '{held.Key}' is not in the {containerKind} any more.";
            member["payload"] = flat.DeepClone();
            return null;
        }
        if (!IsContainerKind(containerKind) || payload[containerKind] is not JsonObject head || !Heads.TryGetValue(held.Kind, out var rows))
            return $"The {held.Kind} '{held.Key}' is not the head of this {containerKind}.";
        var origin = head["origin"] as JsonObject;
        if (rows is null)
        {
            foreach (var name in head.Select(p => p.Key).Where(n => !HeadOwn.Contains(n)).ToList()) head.Remove(name);
            foreach (var (name, value) in flat)
                if (!HeadOwn.Contains(name)) head[name] = value?.DeepClone();
        }
        else
        {
            if (flat.Select(p => p.Key).FirstOrDefault(n => !rows.ContainsKey(n)) is { } unknown)
                return $"'{unknown}' has no section for a {held.Kind} (the mapping table of chapter 14).";
            var named = (origin?["props"] as JsonArray)?.Select(Str).ToHashSet(StringComparer.Ordinal);
            foreach (var place in rows.GroupBy(r => r.Value))
            {
                var (section, property) = place.Key;
                var name = place.Select(r => r.Key).FirstOrDefault(flat.ContainsKey);
                if (name is null)
                {
                    // a record workflow's legacy is the converter's stage map, not a property of the old document: it stays
                    if (section == "legacy" && held.Kind == "workflow" && named is not null && !named.Contains("legacy")) continue;
                    if (property is null) payload.Remove(section);
                    else (payload[section] as JsonObject)?.Remove(property);
                    continue;
                }
                var value = flat[name]?.DeepClone();
                if (section == "fields" && containerKind == Model) StandardTexts.TakeOut(value, payload[section]);
                if (property is null) payload[section] = value;
                else
                {
                    if (payload[section] is not JsonObject target) payload[section] = target = new JsonObject();
                    target[property] = value;
                }
            }
        }
        if (origin is not null)
        {
            // SCRUM-767: the names keep their order and new ones follow, so a document that comes back with its properties sorted (an import) gives the same container
            var old = (origin["props"] as JsonArray ?? []).Select(Str).OfType<string>().Where(flat.ContainsKey).ToList();
            origin["props"] = new JsonArray(old.Concat(flat.Select(p => p.Key)).Distinct(StringComparer.Ordinal).Select(p => (JsonNode?)JsonValue.Create(p)).ToArray());
        }
        return null;
    }

    /// <summary>
    /// SCRUM-1315: changes the old definition (<paramref name="kind"/>, <paramref name="key"/>) inside the container <paramref name="payload"/>: <paramref name="change"/> gets its old document
    /// and answers a problem or null; the changed document is put back by <see cref="Replace"/>. The designers edit an old key held by a container through this.
    /// </summary>
    public static string? Edit(string containerKind, string containerKey, JsonObject payload, string kind, string key, Func<JsonObject, string?> change)
    {
        if (Locate(containerKind, containerKey, payload, kind, key) is not { } held) return $"The {kind} '{key}' is not in the {containerKind} '{containerKey}'.";
        if (JsonNode.Parse(held.PayloadJson) is not JsonObject flat) return $"The {kind} '{key}' is not a JSON object.";
        return change(flat) ?? Replace(containerKind, payload, held, flat);
    }

    /// <summary>
    /// SCRUM-1250 (N5): the places of a sectioned container that nothing reads: a filled section no row of <see cref="Heads"/> (for the head's old kind) and no member section reads
    /// (<c>Section</c> true; for example a model's <c>numbering</c>, a flow's <c>actors</c>, a module's <c>settings</c>), and an unknown property inside a section that is read (<c>Section</c> false;
    /// in the head section, a section read property by property, the <c>menu</c> and its entries, the module's <c>contents</c>). A place whose value is the same in
    /// <paramref name="published"/> is not named: a row already stored is never refused for it (the start only logs it). The module's <c>contents</c> is the converter's list of the module's
    /// models, flows and screens (chapter 14): kept, only its shape is asked.
    /// </summary>
    public static IReadOnlyList<UnreadPlace> Unread(string kind, JsonObject payload, JsonObject? published = null)
    {
        var found = new List<UnreadPlace>();
        if (!IsContainerKind(kind) || !IsSectioned(kind, payload)) return found;
        var oldKind = DefaultOrigin[kind];
        if (payload[kind] is JsonObject head && head["origin"] is { } originNode)
        {
            if (originNode is not JsonObject origin || Str(origin["kind"]) is not { } k || !(Heads.ContainsKey(k) || k == "page")) return found;   // a broken origin: Expand tells it
            oldKind = k;
        }
        var rows = oldKind == "page" ? null : Heads[oldKind];
        var whole = rows?.Values.Where(r => r.Property is null).Select(r => r.Section).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
        var parts = rows is null ? new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
            : rows.Values.Where(r => r.Property is not null).GroupBy(r => r.Section, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Select(r => r.Property!).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        void Unknown(JsonNode? node, string section, IEnumerable<string> path, IReadOnlySet<string> allowed, string place)
        {
            if (node is not JsonObject o) return;
            foreach (var (prop, inner) in o)
                if (!(inner is null || (inner is JsonObject && ModelSections.Is(kind, section))) && !allowed.Contains(prop) && !SameAt(published, [section, .. path, prop], inner)) found.Add(new(place + "/" + Escape(prop), prop, false));
        }
        foreach (var (name, value) in payload)
        {
            if (!Sections[kind].Contains(name) || Contained.ContainsKey(name) || !Filled(value)) continue;   // an unknown section is told by Expand; a member section by its old kind
            if (kind == Model && name == ModelImportSection.Name) continue;   // SCRUM-1250 (E1): read whole by ModelImportSection
            var at = "/" + Escape(name);
            if (ModelSections.Is(kind, name)) { Unknown(value, name, [], parts.GetValueOrDefault(name) ?? new HashSet<string>(StringComparer.Ordinal), at); continue; }   // SCRUM-1328: its entries are read by ModelSections
            if (MenuSection.In(kind) && name == MenuSection.Name)
            {
                var (list, inside, around) = kind == Module ? ("items", MenuSection.ItemProperties, MenuSection.SectionProperties)
                    : ("links", MenuSection.PlaceProperties, value?["links"] is null ? MenuSection.PlaceProperties : new HashSet<string>(StringComparer.Ordinal) { "links" });
                Unknown(value, name, [], around, at);
                if (value?[list] is JsonArray items)
                    for (var i = 0; i < items.Count; i++) Unknown(items[i], name, [list, i.ToString(System.Globalization.CultureInfo.InvariantCulture)], inside, $"{at}/{list}/{i}");
                continue;
            }
            if (kind == Module && name == "contents") { Unknown(value, name, [], ModuleContents.Lists.Keys.ToHashSet(StringComparer.Ordinal), at); continue; }
            if (name == kind)
            {
                // the head section: the converter's own properties, then what the head's old kind reads (a screen: everything; a screen headed by a page: nothing more)
                if (oldKind == "screen") continue;
                var known = new HashSet<string>(HeadOwn, StringComparer.Ordinal);
                if (parts.TryGetValue(name, out var read)) known.UnionWith(read);
                if (oldKind == "record-type") known.Add("legacy");   // a record type's model.legacy is the converter's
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

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
