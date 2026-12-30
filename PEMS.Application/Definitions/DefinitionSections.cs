using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>The four kinds of a definition: <c>model</c>, <c>module</c>, <c>flow</c> and <c>screen</c>. A definition is a set of named sections; the pages,
/// forms, sources, actions and other parts stand in them, and the engines read each part by its own name and key.</summary>
public static partial class DefinitionSections
{
    public const string Model = "model", Flow = "flow", Screen = "screen", Module = "module";

    /// <summary>The kinds, in the order they are shown, also the folders of the shipped package. Nothing else is stored, versioned or published.</summary>
    public static readonly IReadOnlyList<string> ContainerKinds = [Model, Module, Flow, Screen];

    /// <summary>The member sections and the part each entry of one is (MEMBER_KIND of the converter).</summary>
    public static readonly IReadOnlyDictionary<string, string> Contained = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["pages"] = "page", ["forms"] = "form", ["sources"] = "data-source", ["actions"] = "action",
        ["permissions"] = "permission-set", ["seed"] = "reference-data", ["components"] = "component",
        ["layouts"] = "layout",
    };

    /// <summary>The sections of each container kind (SECTION_ORDER of the converter); the ones no row of <see cref="Heads"/> reads are reserved, accepted and
    /// not read yet.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Sections = DefinitionCatalog.Sections;

    /// <summary>What the engines read as the head of a definition: the property they ask for and where it stands (section, property in the section; null = the
    /// whole section). A screen's head is its own section.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, (string Section, string? Property)>?> Heads =
        new Dictionary<string, IReadOnlyDictionary<string, (string Section, string? Property)>?>(StringComparer.Ordinal)
        {
            ["model"] = Rows(("titleField", "model", "titleField"),
                ("system", "model", "system"), ("fields", "fields", null),
                ("indexes", "storage", "indexes"), ("unique", "rules", "unique"), ("rules", "rules", "validation"), ("rowAccess", "access", "rowAccess"),
                    ("rights", "access", "rights"),
                ("adopt", "storage", "adopt"),   // an adopted EF table (storage.adopt, F1 of the fast waves)
                ("changed", "storage", "changed"),   // the fields whose type changed after they were published (storage.changed, FieldChange)
                // the knowledge-base entry of a record
                ("singleton", "model", "singleton"), ("options", "model", "options"), ("reminders", "reminders", null),
                ("search", "search", null), ("index", "index", null),
                ("everyone", "access", "everyone"), ("accessOf", "access", "of"), ("derivedOff", "access", "derivedOff"), ("derived", "access", "derived"),
                    ("grants", "access", "grants"), ("fixed", "access", "fixed"),
                ("permissions", "access", "permissions"), ("listPage", "list", "page"),   // the permissions the model names itself, and its list
                ("gates", "access", "gates"), ("conditions", "access", "conditions"),   // the named row gates
                ("detailPage", "detail", "page"),   // detail.page
                ("attachments", "storage", "attachments"),   // the files of a record (storage.attachments, ModelAttachments)
                ("follows", "storage", "follows"),   // a row for every row of a platform table (storage.follows, RecordFollows)
                ("persons", "storage", "persons"),   // the rows name responsible persons (storage.persons, PersonSources)
                ("link", "link", null), ("palette", "palette", null)),   // the page of a record by document type and the palette actions (ModelLinks)
            ["flow"] = Rows(("module", "flow", "module"), ("context", "flow", "context"), ("name", "flow", "name"), ("description", "flow", "description"),
                ("slug", "flow", "slug"),
                ("model", "flow", "model"), ("of", "flow", "of"), ("start", "flow", "start"), ("statuses", "statuses", null),
                    ("transitions", "transitions", null), ("legacy", "legacy", null), ("timers", "timers", null), ("rows", "rows", null),
                ("facts", "facts", null),   // the values the flow reads besides the record's own fields
                ("contract", "flow", "contract")),   // what the module's definitions rely on in the workflow
            ["screen"] = null,
            // the shell reads the settings groups (ModuleSettings)
            ["module"] = Rows(("enabled", "module", "enabled"), ("enabledFrom", "module", "enabledFrom"), ("order", "module", "order"),
                ("license", "module", "license"), ("settings", "settings", null)),
        };

    public static string MemberSection(string oldKind) => Contained.First(c => c.Value == oldKind).Key;

    /// <summary>The place of an entry of a section (a JSON Pointer), and back: the names of a pointer.</summary>
    public static string PlaceOf(string section, string key) => "/" + section + "/" + Escape(key);

    public static IReadOnlyList<string> Parts(string pointer) => pointer.Length == 0 ? [] : pointer.Split('/').Skip(1).Select(Unescape).ToList();

    // what a head section says of the definition itself, not of what the engines read
    private static readonly HashSet<string> HeadOwn = new(StringComparer.Ordinal) { "module", "slug" };

    private static readonly string[] MemberProperties = ["version", "title", "description", "payload", "appKey"];

    private static IReadOnlyDictionary<string, (string, string?)> Rows(params (string Old, string Section, string? Property)[] rows)
        => rows.ToDictionary(r => r.Old, r => (r.Section, r.Property), StringComparer.Ordinal);

    public static bool IsContainerKind(string? kind) => kind is Model or Flow or Screen or Module;

    private static JsonObject WrittenOut(JsonObject payload, List<DefinitionFieldError> problems, ModulePieces? modules = null)
    {
        var whole = FilteredParts.WholeLists(SharedPieces.Whole(payload, problems, modules));
        return SeedRows.Whole(GrantShapes.Whole(StepShapes.Whole(PartShapes.WholeSections(whole))));
    }

    /// <summary>Every part the definition gives: its head (if it says anything) and what its member sections hold, in section order.</summary>
    public static SectionedContainer Expand(string kind, string key, JsonObject payload, ModulePieces? modules = null)
    {
        var problems = new List<DefinitionFieldError>();
        var found = new List<SectionedDefinition>();
        if (!IsContainerKind(kind))
            { problems.Add(new("", "unknown-kind", "Def_Err_Type", $"'{kind}' is not a container kind (model, flow, screen, module)."));
                return new(kind, key, found, problems); }
        var nested = NestedDefinitions.In(kind, payload, problems);
        var whole = payload;
        payload = WrittenOut(NestedDefinitions.Without(kind, payload), problems, modules);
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
                { problems.Add(new("/" + section, "wrong-type", "Def_Err_Type", $"{section} maps a key to {{ version, title, description, payload }}."));
                    continue; }
            foreach (var (oldKey, value) in entries)
            {
                var at = PlaceOf(section, oldKey);
                if (string.IsNullOrWhiteSpace(oldKey)) { problems.Add(new(at, "invalid-key", "Def_Err_Key", "A key is not empty.")); continue; }
                if (ModelSections.IsShort(section, value)) continue;   // read by ModelSections
                if (value is not JsonObject entry || entry["payload"] is not JsonObject held)
                    { problems.Add(new(at, "wrong-type", "Def_Err_Type", "A part is { version, title, description, payload }.")); continue; }
                if (entry["title"] is not (null or JsonObject))
                    { problems.Add(new(at + "/title", "required", "Def_Err_Required", "title is a text in fa and en; without it the definition has the title "
                        + "of its container.")); continue; }
                foreach (var extra in entry.Select(p => p.Key).Where(p => !MemberProperties.Contains(p)))
                    problems.Add(DefinitionFieldError.Unknown(at + "/" + extra, $"'{extra}' is not a property of a held definition."));
                int? version = entry["version"] is null ? null : WholeNumber(entry["version"]) is { } n and > 0 ? n : -1;
                if (version == -1) { problems.Add(new(at + "/version", "wrong-type", "Def_Err_Type", "version is a whole number above 0.")); continue; }
                var appKey = entry["appKey"] is null ? null : Word(entry["appKey"]);
                if (entry["appKey"] is not null && appKey is null)
                    { problems.Add(new(at + "/appKey", "wrong-type", "Def_Err_Type", "appKey is text.")); continue; }
                found.Add(new(oldKind, oldKey, held.ToJsonString(), entry["title"]?.ToJsonString(), entry["description"]?.ToJsonString(), version,
                    at + "/payload", appKey));
            }
        }
        foreach (var (nest, entry, inner) in nested)
        {
            var held = Expand(nest.Kind, nest.Key, NestedDefinitions.Named(key, whole, nest, inner), modules);
            problems.AddRange(held.Problems.Select(p => p with { Pointer = nest.At + p.Pointer }));
            if (nest.Kind == Screen && held.Problems.Count == 0 && held.Definitions.All(d => d.Kind == MenuSection.Kind)) problems.Add(ScreenFields.Empty(nest.Entry));
            found.AddRange(held.Definitions.Select(d => d.In(nest, entry)));
        }
        foreach (var twice in found.Where(d => !d.Own).GroupBy(d => (d.Kind, d.Key, d.AppKey)).Where(g => g.Count() > 1))
            problems.Add(new(twice.Last().Place, "duplicate-key", "Def_Err_Duplicate",
                $"The {twice.Key.Kind} '{twice.Key.Key}' stands twice in this {kind}."));
        return new(kind, key, found, problems);
    }

    /// <summary>The head of the definition, as the engines read it: one document made from its sections; null when they say nothing.</summary>
    public static SectionedDefinition? Head(string kind, string key, JsonObject payload, ICollection<DefinitionFieldError>? problems = null)
    {
        problems ??= new List<DefinitionFieldError>();
        if (!IsContainerKind(kind)) return null;
        if (payload[kind] is not (null or JsonObject)) { problems.Add(new("/" + kind, "wrong-type", "Def_Err_Type", $"{kind} is an object.")); return null; }

        var flat = new JsonObject();
        if (Heads[kind] is { } rows)
        {
            foreach (var (prop, row) in rows)
                if (row.Property is not null && payload[row.Section] is not (null or JsonObject)) NoObject(problems, row, prop);
                else Take(prop, row.Property is null ? payload[row.Section] : (payload[row.Section] as JsonObject)?[row.Property]);
        }
        else
            foreach (var (prop, value) in payload[kind] as JsonObject ?? []) if (!HeadOwn.Contains(prop)) Take(prop, value);
        return flat.Count == 0 ? null : new(kind, key, flat.ToJsonString(), null, null, null, "");

        void Take(string prop, JsonNode? value)
        {
            value = value?.DeepClone();
            if (prop == "legacy") value = LegacyShapes.OfFlow(value, key);
            if (value is not null) flat[prop] = value;
            if (prop == "fields" && kind == Model) StandardTexts.WriteOut(flat[prop]);
            if (prop is "statuses" or "transitions" && kind == Flow) StandardTexts.WriteStates(flat[prop]);
            if (prop != "adopt" || flat[prop] is not JsonObject adopt) return;
            AdoptedColumns.WriteOut(adopt, payload["fields"], (payload["storage"] as JsonObject)?["changed"]);
            adopt.Remove(AdoptedColumns.Own);   // the head says it by the column it does not give (KeepOwn)
        }
    }

    /// <summary>A section that has to be an object and is not: told once, else its content would be lost without a word.</summary>
    private static void NoObject(ICollection<DefinitionFieldError> problems, (string Section, string? Property) row, string prop)
    {
        if (problems.All(p => p.Pointer != "/" + row.Section))
            problems.Add(new("/" + row.Section, "wrong-type", "Def_Err_Type", $"{row.Section} is an object: {prop} is its property {row.Property}."));
    }
}
