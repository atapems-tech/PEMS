using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// every definition file is one of four containers, <c>model</c>,
/// <c>flow</c>, <c>screen</c> or <c>module</c>, whose <c>payload</c> is a set of named sections. This is the one place that reads them, pure (no I/O), by the
/// converter's own rule (its <c>unpack</c>): a container gives (a) the old definitions its member sections hold, each keyed by its old key with its document
/// unchanged (<see cref="Contained"/>), and (b) its head: the old document it was made from, given back from the sections by <c>origin</c> (<c>kind</c>,
/// <c>key</c>, <c>props</c>) and the mapping table <see cref="Heads"/> (a model, a record type under its old key, a workflow, a screen, a module), which the
/// engines already read, and (c) for a module its <c>menu</c> section as the menu definition <c>{module}-menu</c> (<see cref="MenuSection"/>). Every section is
/// optional: a missing one is the default. Nothing is
/// improved here: the move is mechanical, so every old address (/p, /f, /d, /a, menus, grants, history by kind and key) keeps working.
/// </summary>
public static partial class DefinitionSections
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

    /// <summary>The sections of each container kind (SECTION_ORDER of the converter); the ones no row of <see cref="Heads"/> reads are reserved, accepted and
    /// not read yet.</summary>
    /// <remarks>the names and their order are the catalog's (<see cref="DefinitionCatalog.Sections"/>, the document <c>definition-catalog.json</c>), the one
    /// place the definition editor also reads: a new section is written there, with its description, and nowhere else.</remarks>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Sections = DefinitionCatalog.Sections;

    /// <summary>
    /// The mapping table (HEAD_MAP of the converter): old kind, then old payload property to (section, property in the section; null = the whole section). A
    /// screen has no rows: every property of its <c>screen</c> section is the old screen's. A new row goes here, into HEAD_MAP and into chapter 14 in the same
    /// commit.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string Section, string? Property)>?> Heads =
        new Dictionary<string, IReadOnlyDictionary<string, (string Section, string? Property)>?>(StringComparer.Ordinal)
        {
            ["record-type"] = Rows(("titleField", "model", "titleField"), ("fields", "fields", null), ("permissions", "access", "permissions"),
                ("listPage", "list", "page"),
                ("unique", "rules", "unique"), ("rules", "rules", "validation"), ("rowAccess", "access", "rowAccess"), ("defaults", "defaults", null),
                    ("reminders", "reminders", null),
                ("search", "search", null)),
            ["model"] = Rows(("titleField", "model", "titleField"), ("legacy", "model", "legacy"), ("workflow", "model", "workflow"),
                ("system", "model", "system"), ("fields", "fields", null),
                ("indexes", "storage", "indexes"), ("unique", "rules", "unique"), ("rules", "rules", "validation"), ("rowAccess", "access", "rowAccess"),
                    ("rights", "access", "rights"),
                ("adopt", "storage", "adopt"),   // an adopted EF table (storage.adopt, F1 of the fast waves)
                ("changed", "storage", "changed"),   // the fields whose type changed after they were published (storage.changed, FieldChange)
                // the knowledge-base entry of a record
                ("singleton", "model", "singleton"), ("reminders", "reminders", null), ("search", "search", null), ("index", "index", null),
                ("everyone", "access", "everyone"), ("accessOf", "access", "of"), ("derivedOff", "access", "derivedOff"), ("derived", "access", "derived"),
                    ("grants", "access", "grants"), ("fixed", "access", "fixed"),
                ("permissions", "access", "permissions"), ("listPage", "list", "page"),   // the permissions the model names itself, and its list
                ("gates", "access", "gates"), ("conditions", "access", "conditions"),   // the named row gates
                ("phaseAccess", "access", "phaseAccess"),   // what each phase of a record lets a user do with its parts
                ("detailPage", "detail", "page"),   // detail.page
                ("attachments", "storage", "attachments"),   // the files of a record (storage.attachments, ModelAttachments)
                ("follows", "storage", "follows"),   // a row for every row of a platform table (storage.follows, RecordFollows)
                ("persons", "storage", "persons"),   // the rows name responsible persons (storage.persons, PersonSources)
                ("link", "link", null), ("palette", "palette", null)),   // the page of a record by document type and the palette actions (ModelLinks)
            ["workflow"] = Rows(("module", "flow", "module"), ("context", "flow", "context"), ("name", "flow", "name"), ("description", "flow", "description"),
                ("slug", "flow", "slug"),
                ("model", "flow", "model"), ("of", "flow", "of"), ("start", "flow", "start"), ("stages", "statuses", null), ("statuses", "statuses", null),
                    ("transitions", "transitions", null), ("legacy", "legacy", null), ("timers", "timers", null), ("rows", "rows", null),
                ("facts", "facts", null),   // the values the flow reads besides the record's own fields
                ("contract", "flow", "contract")),   // what the module's definitions rely on in the workflow (PemsWorkflowContracts)
            ["screen"] = null,
            // the shell reads the settings groups (ModuleSettings)
            ["module"] = Rows(("enabled", "module", "enabled"), ("enabledFrom", "module", "enabledFrom"), ("order", "module", "order"),
                ("license", "module", "license"), ("settings", "settings", null)),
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
    private static readonly HashSet<string> FlatModel = new(StringComparer.Ordinal) { "$schema", "fields", "indexes", "changed", "titleField", "workflow",
        "rules", "search", "reminders", "index", "rowAccess", "legacy", "unique", "adopt", "singleton", "rights", "system", "everyone", "accessOf",
        "derivedOff", "derived", "grants", "fixed", "detailPage", "attachments", "gates", "conditions", "follows", "persons", "phaseAccess", "link", "palette",
        "permissions", "listPage" };

    private static readonly string[] MemberProperties = ["version", "title", "description", "payload", "appKey"];

    private static IReadOnlyDictionary<string, (string, string?)> Rows(params (string Old, string Section, string? Property)[] rows)
        => rows.ToDictionary(r => r.Old, r => (r.Section, r.Property), StringComparer.Ordinal);

    /// <summary>True for the four container kinds.</summary>
    public static bool IsContainerKind(string? kind) => kind is Model or Flow or Screen or Module;

    /// <summary>
    /// True when <paramref name="payload"/> of a container kind is sectioned. A <c>flow</c> always is; a model, screen or module of today's flat shape is not
    /// (old kind folders stay accepted while the files move), so it is read as it is.
    /// </summary>
    public static bool IsSectioned(string kind, JsonObject payload) => kind switch
    {
        Flow => true,
        Model => payload["rules"] is JsonObject || payload.Any(p => !FlatModel.Contains(p.Key)),
        Screen => payload.ContainsKey(Screen) || payload.Any(p => Contained.ContainsKey(p.Key)),
        Module => payload.Any(p => p.Key != "settings" && Sections[Module].Contains(p.Key)),   // a flat head { enabled, settings } is not a sectioned container
        _ => false,
    };

    /// <summary>The sections with the shared pieces filled in and the parts, the steps and the grants that are written short in full.</summary>
    private static JsonObject WrittenOut(JsonObject payload, List<DefinitionFieldError> problems, ModulePieces? modules = null)
        => GrantShapes.Whole(StepShapes.Whole(PartShapes.WholeSections(FilteredParts.WholeLists(OldTargets.Read(OldWords.Read(SharedPieces.Whole(payload, problems, modules)))))));

    /// <summary>
    /// Every definition the container gives: its head (if it has one) and the old definitions its member sections hold, in section order. The payloads are not
    /// checked here; the loader runs the old kind's check on each (<see cref="SectionedDefinition.Pointer"/> says where).
    /// <see cref="SectionedContainer.Problems"/> lists what is wrong with the sections. <paramref name="modules"/>: the pieces of the modules at hand,
    /// when they are not the published ones.
    /// </summary>
    public static SectionedContainer Expand(string kind, string key, JsonObject payload, ModulePieces? modules = null)
    {
        var problems = new List<DefinitionFieldError>();
        var found = new List<SectionedDefinition>();
        if (!IsContainerKind(kind))
            { problems.Add(new("", "unknown-kind", "Def_Err_Type", $"'{kind}' is not a container kind (model, flow, screen, module)."));
                return new(kind, key, found, problems); }
        payload = WrittenOut(payload, problems, modules);
        foreach (var (name, _) in payload)
            if (name != "$schema" && !Sections[kind].Contains(name))
                problems.Add(new("/" + name, "unknown-section", "Def_Err_UnknownProperty", $"'{name}' is not a section of a {kind}."));
        if (kind == Module) problems.AddRange(ModulePieces.Problems(Word(payload[Module]?["slug"]) ?? key, payload));
        if (Head(kind, key, payload, problems) is { } own) found.Add(own);
        if (MenuSection.Read(kind, key, payload, problems) is { } menu) found.Add(menu);
        // the staged import's six actions
        if (kind == Model && Sections[Model].Contains(ModelImportSection.Name)) found.AddRange(ModelImportSection.Read(key, payload, problems));
        // the pages, forms, screens, sources and actions of list, detail, views and form; The short members
        found.AddRange(ModelArrangements.Read(payload, problems));
        foreach (var (section, oldKind) in Contained)
        {
            if (!Sections[kind].Contains(section) || payload[section] is not { } node) continue;
            if (node is not JsonObject entries)
                { problems.Add(new("/" + section, "wrong-type", "Def_Err_Type", $"{section} maps an old key to {{ version, title, description, payload }}."));
                    continue; }
            foreach (var (oldKey, value) in entries)
            {
                var at = PlaceOf(section, oldKey);
                if (string.IsNullOrWhiteSpace(oldKey)) { problems.Add(new(at, "invalid-key", "Def_Err_Key", "An old key is not empty.")); continue; }
                if (ModelSections.IsShort(section, value)) continue;   // read by ModelSections
                if (value is not JsonObject entry || entry["payload"] is not JsonObject held)
                    { problems.Add(new(at, "wrong-type", "Def_Err_Type", "A held definition is { version, title, description, payload } with its old payload "
                        + "unchanged.")); continue; }
                if (entry["title"] is not (null or JsonObject))
                    { problems.Add(new(at + "/title", "required", "Def_Err_Required", "title is a text in fa and en; without it the definition has the title "
                        + "of its container.")); continue; }
                foreach (var extra in entry.Select(p => p.Key).Where(p => !MemberProperties.Contains(p)))
                    problems.Add(DefinitionFieldError.Unknown(at + "/" + extra, $"'{extra}' is not a property of a held definition."));
                int? version = entry["version"] is null ? null : entry["version"] is JsonValue vv && vv.TryGetValue<int>(out var n) && n > 0 ? n : -1;
                if (version == -1) { problems.Add(new(at + "/version", "wrong-type", "Def_Err_Type", "version is a whole number above 0.")); continue; }
                var appKey = entry["appKey"] is null ? null : Word(entry["appKey"]);
                if (entry["appKey"] is not null && appKey is null)
                    { problems.Add(new(at + "/appKey", "wrong-type", "Def_Err_Type", "appKey is text.")); continue; }
                found.Add(new(oldKind, oldKey, held.ToJsonString(), entry["title"]?.ToJsonString(), entry["description"]?.ToJsonString(), version,
                    at + "/payload", appKey));
            }
        }
        foreach (var twice in found.Where(d => !d.Own).GroupBy(d => (d.Kind, d.Key, d.AppKey)).Where(g => g.Count() > 1))
            problems.Add(new(twice.Last().Pointer, "duplicate-key", "Def_Err_Duplicate",
                $"The {twice.Key.Kind} '{twice.Key.Key}' stands twice in this {kind}."));
        return new(kind, key, found, problems);
    }

    /// <summary>
    /// The container's head: the old document it was made from (<c>origin.kind</c> under <c>origin.key</c>), its payload given back from the sections: each
    /// name of <c>origin.props</c> in its order, then any other row of <see cref="Heads"/> a later step filled. What the converter added (<c>module</c>,
    /// <c>slug</c>, <c>origin</c>, a record type's <c>model.legacy</c>, a record workflow's <c>legacy</c>) is not part of it. Null when the container has none:
    /// a screen headed by a page (the page is in <c>pages</c>), the module <c>core</c>, a container without its head section. A container without <c>origin</c>
    /// (written after the conversion) is its own kind's document under its key, when its sections give any property.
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
            var k = Word(origin?["kind"]);
            if (k == "page") return null;   // a page heads its own screen: the page itself is in pages
            var ok = Word(origin?["key"]);
            if (k is null || ok is null || !Heads.ContainsKey(k) || origin!["props"] is not JsonArray list || list.Any(p => Word(p) is null))
            {
                problems.Add(new("/" + kind + "/origin", "wrong-type", "Def_Err_Type",
                    "origin is { kind, key, props }: the old kind (record-type, model, workflow, screen, module or page), its old key and its payload's "
                    + "property names."));
                return null;
            }
            (oldKind, oldKey, props) = (k, ok, list.Select(p => Word(p)!).ToList());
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
            else if (row.Property is not null && payload[row.Section] is not (null or JsonObject)) return NoObject(problems, row, prop);
            else value = row.Property is null ? payload[row.Section] : (payload[row.Section] as JsonObject)?[row.Property];
            if (value is not null) flat[prop] = value.DeepClone();
            if (prop == "fields" && kind == Model) StandardTexts.WriteOut(flat[prop]);
            if (prop == "adopt") AdoptedColumns.WriteOut(flat[prop] as JsonObject, payload["fields"]);
            if (prop == "legacy" && kind == Model) AdoptedColumns.WriteOldNames(flat[prop] as JsonObject, payload["fields"]);
            return true;
        }
        foreach (var prop in props ?? new List<string>())
            if (!Take(prop))
                problems.Add(DefinitionFieldError.Unknown("/" + kind + "/origin/props",
                    $"'{prop}' has no section for a {oldKind} (the mapping table of chapter 14)."));
        if (rows is null)
            foreach (var (prop, _) in head) Take(prop);
        else
            foreach (var (prop, row) in rows)
                // a flow of a model written without an origin names its statuses "statuses"; "stages" is the word of the old record workflow for the same
                // section a record workflow's legacy is the converter's stage map
                if (!(prop == "stages" && props is null && head["model"] is not null)
                    && !(row.Section == "legacy" && oldKind == "workflow" && props is not null && !props.Contains("legacy")))
                    Take(prop);
        if (props is null && flat.Count == 0) return null;   // nothing in the sections (the module core: { slug } alone)
        return new(oldKind, oldKey, flat.ToJsonString(), null, null, null, "");
    }

    /// <summary>A section that has to be an object and is not: told once, else its content would be lost without a word.</summary>
    private static bool NoObject(ICollection<DefinitionFieldError> problems, (string Section, string? Property) row, string prop)
    {
        if (problems.All(p => p.Pointer != "/" + row.Section))
            problems.Add(new("/" + row.Section, "wrong-type", "Def_Err_Type", $"{row.Section} is an object: {prop} is its property {row.Property}."));
        return true;
    }

    /// <summary>
    /// a screen container may say in its head that it replaces old screens, <c>"screen": { "slug": "staged-import-review", "replaces": ["mdr-import-review",
    /// "other.old-slug"] }</c>. An entry is the slug of a screen of the same module or <c>module.slug</c>; the result is the (kind, key) rows the old screens
    /// were stored under: the screen container <c>module.slug</c> and the page of the slug. The seeder archives them
    /// (<c>IDefinitionShipper.ArchiveReplacedAsync</c>); the old address is then answered by the route table. Nothing for a container that is not a screen or
    /// has no list.
    /// </summary>
    public static IReadOnlyList<(string Kind, string Key)> Replaced(string kind, string key, JsonObject payload)
    {
        var found = new List<(string, string)>();
        if (kind != Screen || payload[kind] is not JsonObject head || head["replaces"] is not JsonArray list) return found;
        var module = Word(head["module"]);
        foreach (var entry in list.Select(Word).Where(e => e is not null))
        {
            var (container, slug) = entry!.Contains('.', StringComparison.Ordinal) ? (entry, entry[(entry.IndexOf('.', StringComparison.Ordinal) + 1)..])
                : (module is null ? entry : module + "." + entry, entry);
            if (container == key) continue;   // a screen never replaces itself
            found.Add((Screen, container));
            if (!found.Contains(("page", slug))) found.Add(("page", slug));
        }
        return found;
    }
}
