using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Seed;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1313: the shipped definitions by old kind and key, whether one is still its own file (<c>{kind}/core/{key}.json</c>) or is held in a sectioned container (<c>model</c>, <c>flow</c>,
/// <c>screen</c>, <c>module</c>), read through the product's own reader (<see cref="ShippedDefinitionFiles"/>, the same <c>DefinitionSections</c> as the loader). Tests read the package here,
/// never by path, so they keep passing when the old kind folders go.
/// </summary>
public static class ShippedDefinitions
{
    /// <summary>Another package to read in place of the shipped one (PEMS_TEST_DEFINITIONS), to compare the pages of two packages on one build.</summary>
    private static readonly string? Given = Environment.GetEnvironmentVariable("PEMS_TEST_DEFINITIONS") is { Length: > 0 } folder ? folder : null;

    /// <summary>The source package (PEMS.Persistence/Definitions/System of the repository); the copy next to the tests (definitions-system) when no repository is found.</summary>
    public static string Folder { get; } = Given ?? Locate();

    /// <summary>As at every start of the program: the pieces the modules share and the seeds are known before a test reads a container.</summary>
#pragma warning disable CA2255   // the test run is the application here
    [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
    internal static void ShipPieces()
    {
        ShippedDefinitionFiles.Pieces(Folder).Ship();
        InstalledSeeds.Take(() => ShippedDefinitionFiles.Held(Copy));   // as the installer gives them
    }

    /// <summary>The copy of the package the build puts next to the tests (definitions-system), what the seeder reads at start.</summary>
    public static string Copy => Given ?? Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName);

    private static string Locate()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "PEMS.Persistence", "Definitions", "System"))) dir = dir.Parent;
        return dir is null ? Copy : Path.Combine(dir.FullName, "PEMS.Persistence", "Definitions", "System");
    }

    /// <summary>The definition, or null when the package has none; a page as its users see it, with the tables of the models it shows (<see cref="Drawn"/>).</summary>
    public static ShippedFileDefinition? Find(string kind, string key, string? folder = null)
        => folder is null || folder == Folder ? Once(Found, (Kind: kind, Key: key), at => FindIn(Folder, at.Kind, at.Key)) : FindIn(folder, kind, key);

    private static ShippedFileDefinition? FindIn(string folder, string kind, string key) => Raw(folder, kind, key) is { } found ? Drawn(found, folder) : null;

    private static ShippedFileDefinition? Raw(string folder, string kind, string key) => ShippedDefinitionFiles.OfKind(folder, kind).FirstOrDefault(d => d.Key == key);

    // SCRUM-1510: the package does not change while the tests run, so what is worked out from it is worked out once for all of them
    private static readonly ConcurrentDictionary<(string Kind, string Key), Lazy<ShippedFileDefinition?>> Found = new();
    private static readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<ShippedFileDefinition>>> OfKind = new();
    private static readonly ConcurrentDictionary<(string Kind, string Key), Lazy<string>> Payloads = new();

    private static TValue Once<TKey, TValue>(ConcurrentDictionary<TKey, Lazy<TValue>> known, TKey key, Func<TKey, TValue> read) where TKey : notnull
        => known.GetOrAdd(key, k => new(() => read(k))).Value;

    /// <summary>SCRUM-1428: a page with every table of a model it names (<c>def:&lt;key&gt;</c>) in its place, filled in by the engine; a model with the access and choices it takes from another; any other definition as it is.</summary>
    private static ShippedFileDefinition Drawn(ShippedFileDefinition page, string folder)
    {
        if (page.Kind == "model" && page.Envelope["payload"] is JsonObject model && BorrowedModelParts.ModelsOf(model).Count > 0)
        {
            var whole = (JsonObject)page.Envelope.DeepClone();
            whole["payload"] = BorrowedModelParts.Whole(model, other => Raw(folder, "model", other)?.Envelope["payload"] as JsonObject);
            return page with { Envelope = whole };
        }
        if (page.Kind != "page" || page.Envelope["payload"] is not JsonObject payload) return page;
        var copy = (JsonObject)page.Envelope.DeepClone();
        var changed = false;
        foreach (var regions in new[] { copy["payload"]!["regions"], copy["payload"]!["details"]?["payload"]?["regions"] }.OfType<JsonObject>())
            foreach (var part in regions.Select(r => r.Value).OfType<JsonArray>().SelectMany(r => r).OfType<JsonObject>())
                if ((string?)part["component"] is { } name && ComponentTemplate.IsDefinitionRef(name) && Raw(folder, "component", ComponentTemplate.KeyOf(name)) is { } table
                    && table.Payload["parameters"]?["asked"] is not null)   // the list of a model, not a component every page fills itself
                {
                    var shown = (JsonObject)ComponentTemplate.ExpandInstances((JsonObject)table.Envelope["payload"]!, ComponentSettings.Options(part), "table").Single()!;
                    foreach (var property in new[] { "component", "settings", "inputs" })
                        if (shown[property] is { } value) part[property] = value.DeepClone(); else part.Remove(property);
                    changed = true;
                }
        return changed ? page with { Envelope = copy } : page;
    }

    /// <summary>True when the package ships the definition (as its own file or in a container).</summary>
    public static bool Exists(string kind, string key, string? folder = null) => Find(kind, key, folder) is not null;

    /// <summary>The envelope { kind, key, appKey, version, title, description, payload } as its own file carries it (a copy: the test may change it).</summary>
    public static JsonObject Load(string kind, string key, string? folder = null)
        => Find(kind, key, folder)?.Envelope.DeepClone().AsObject() ?? throw new FileNotFoundException($"The {kind} '{key}' is not shipped.", Path.Combine(folder ?? Folder, kind, "core", key + ".json"));

    /// <summary>The payload of the definition (a copy); a source and an action as they run, with the shipped settings in their expressions (<see cref="ShippedSettings"/>).</summary>
    public static JsonObject Payload(string kind, string key, string? folder = null)
    {
        var payload = (JsonObject)Load(kind, key, folder)["payload"]!;
        return kind is "data-source" or "action" ? ShippedSettings.Filled(payload) : payload;
    }

    /// <summary>The rights a shipped permission set gives, by role.</summary>
    public static ILookup<string, string> Rights(string set)
    {
        static IEnumerable<string> Of(JsonObject grant, string one, string many) => (grant[many] as JsonArray ?? [grant[one]?.DeepClone()]).Select(v => (string)v!);
        return ((JsonArray)Payload("permission-set", set)["grants"]!).OfType<JsonObject>()
            .SelectMany(g => Of(g, "role", "roles").SelectMany(role => Of(g, "permission", "permissions").Select(right => (role, right)))).Distinct()
            .ToLookup(x => x.role, x => x.right);
    }

    /// <summary>The text of the definition as its own file reads (the file itself while it is one).</summary>
    public static string Text(string kind, string key, string? folder = null)
        => Find(kind, key, folder) is { } found ? Text(found) : throw new FileNotFoundException($"The {kind} '{key}' is not shipped.", Path.Combine(folder ?? Folder, kind, "core", key + ".json"));

    /// <summary>The same of one that is read already (indented, the Persian letters as they are).</summary>
    public static string Text(ShippedFileDefinition definition) => definition.Envelope.ToJsonString(Indented);

    private static readonly System.Text.Json.JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The text of a sectioned container file (model, flow, screen, module) as it is shipped: what a test reads when it asks about the whole container, not one definition it holds.</summary>
    public static string ContainerText(string kind, string key, string? folder = null)
    {
        return ApartIn(folder ?? Folder).GetValueOrDefault((kind, key))
            ?? throw new FileNotFoundException($"The {kind} '{key}' is not shipped.", Path.Combine(folder ?? Folder, kind, "core", key + ".json"));
    }

    private static readonly ConcurrentDictionary<string, Lazy<IReadOnlyDictionary<(string Kind, string Key), string>>> Apart = new();

    /// <summary>The text of every model, module, workflow and screen: a workflow held by its model and a screen held by its module apart from it, as if each had a file (SCRUM-1535).</summary>
    private static IReadOnlyDictionary<(string Kind, string Key), string> ApartIn(string folder) => folder == Folder ? Once(Apart, folder, ReadApart) : ReadApart(folder);

    private static IReadOnlyDictionary<(string Kind, string Key), string> ReadApart(string folder)
    {
        var found = new Dictionary<(string Kind, string Key), string>();
        foreach (var kind in DefinitionSections.ContainerKinds.Where(k => Directory.Exists(Path.Combine(folder, k, "core"))))
            foreach (var file in Directory.EnumerateFiles(Path.Combine(folder, kind, "core"), "*.json"))
            {
                var (key, text) = (Path.GetFileNameWithoutExtension(file), File.ReadAllText(file, System.Text.Encoding.UTF8));
                if (ServedDefinitions.Parse(text) is not { } envelope || envelope["payload"] is not JsonObject payload || NestedDefinitions.In(kind, payload) is not { Count: > 0 } nested) { found[(kind, key)] = text; continue; }
                foreach (var (nest, entry, inner) in nested)
                {
                    var own = new JsonObject { ["kind"] = nest.Kind, ["key"] = nest.Key, ["appKey"] = "core", ["version"] = 1 };
                    foreach (var (name, value) in entry) own[name] = name == "payload" ? NestedDefinitions.Named(key, payload, nest, inner).DeepClone() : value?.DeepClone();
                    found[(nest.Kind, nest.Key)] = own.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
                }
                payload.Remove(NestedDefinitions.SectionOf(kind)!);
                found[(kind, key)] = envelope.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }
        return found;
    }

    /// <summary>The keys of the models, modules, workflows or screens the package ships, wherever they stand.</summary>
    public static IReadOnlyList<string> Keys(string kind, string? folder = null)
        => ApartIn(folder ?? Folder).Keys.Where(k => k.Kind == kind).Select(k => k.Key).Order(StringComparer.Ordinal).ToList();

    /// <summary>The payload (the sections) of a sectioned container file, with its shared pieces, named expressions, short members, steps, parts, sources and grants, the titles of its fields and the columns of its adoption written out (SCRUM-1429, SCRUM-1443, SCRUM-1444, SCRUM-1446).</summary>
    public static JsonObject ContainerPayload(string kind, string key, string? folder = null)
        => folder is null || folder == Folder ? (JsonObject)JsonNode.Parse(Once(Payloads, (Kind: kind, Key: key), at => PayloadIn(Folder, at.Kind, at.Key).ToJsonString()))! : PayloadIn(folder, kind, key);

    private static JsonObject PayloadIn(string folder, string kind, string key)
        => Lengthened(kind, key, WithWholeParts(SeedRows.Whole(GrantShapes.Whole(StepShapes.Whole(FilteredParts.WholeLists(SharedPieces.Whole((JsonObject)AsStored(JsonNode.Parse(ContainerText(kind, key, folder))!["payload"])!, [], ShippedDefinitionFiles.Pieces(folder))))))));

    /// <summary>The node as the store keeps it: the names of every object sorted. So a test sees what the program reads, never the order of the file.</summary>
    public static JsonNode? AsStored(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, AsStored(p.Value)))),
        JsonArray a => new JsonArray(a.Select(AsStored).ToArray()),
        _ => node?.DeepClone(),
    };

    // SCRUM-1446: every short part of the pages written out
    private static JsonObject WithWholeParts(JsonObject node)
    {
        foreach (var (name, value) in node.ToList())
            if (name == "parts" && value is JsonObject regions) node[name] = PartShapes.WholeRegions(regions);
            else if (value is JsonObject inner) WithWholeParts(inner);
        return node;
    }

    /// <summary>SCRUM-1429: the sections with every short page, form, source and action as the document it gives, and every column of an adopted table by its name.</summary>
    public static JsonObject Lengthened(string kind, string key, JsonObject payload)
    {
        Write(payload, DefinitionSections.Expand(kind, key, payload).Definitions.Where(d => d.Made && DefinitionSections.Contained.ContainsKey(d.Pointer.Split('/')[1])).ToList());
        if (kind == DefinitionSections.Model) StandardTexts.WriteOut(payload["fields"]);
        if (kind == DefinitionSections.Flow) foreach (var lines in new[] { "statuses", "transitions" }) StandardTexts.WriteStates(payload[lines]);
        AdoptedColumns.WriteOut(payload["storage"]?["adopt"] as JsonObject, payload["fields"], payload["storage"]?["changed"]);
        if (kind == DefinitionSections.Flow && payload["legacy"] is { } flow) payload["legacy"] = LegacyShapes.OfFlow(flow.DeepClone(), key);
        return payload;
    }

    private static void Write(JsonObject payload, IEnumerable<SectionedDefinition> made)
    {
        foreach (var definition in made)
        {
            var section = DefinitionSections.MemberSection(definition.Kind);
            if (payload[section] is null) payload[section] = new JsonObject();
            payload[section]![definition.Key] = definition.Entry();
        }
    }

    /// <summary>SCRUM-1429: the payload of every shipped container of the kinds, written out (<see cref="Lengthened"/>).</summary>
    public static IEnumerable<JsonObject> Containers(params string[] kinds)
        => kinds.SelectMany(kind => Keys(kind).Select(key => ContainerPayload(kind, key)));

    /// <summary>SCRUM-1328: the payload of a container with every entry of its list, detail, views and form written out as the pages, forms, sources and actions it gives, by their old keys; the entries that give a screen (<see cref="ModelArrangements"/>) stay.</summary>
    public static JsonObject Members(string kind, string key, string? folder = null)
    {
        var payload = ContainerPayload(kind, key, folder);
        var made = DefinitionSections.Expand(kind, key, payload).Definitions.Where(d => d.Made && ModelSections.Is(kind, d.Pointer.Split('/')[1]) && !ModelArrangements.Is(payload, d.Pointer)).ToList();
        foreach (var section in payload.Where(s => ModelSections.Is(kind, s.Key)).Select(s => s.Key).ToList())
            foreach (var (entry, _) in ModelSections.Entries(payload[section]).Where(e => !ModelArrangements.Is(payload, DefinitionSections.PlaceOf(section, e.Key))).ToList()) ((JsonObject)payload[section]!).Remove(entry);
        Write(payload, made);
        return payload;
    }

    /// <summary>A settings group of the shipped modules, their entries together (each entry belongs to one module).</summary>
    public static JsonObject Settings(string group)
        => new(All("module").SelectMany(m => JsonNode.Parse(m.PayloadJson)!["settings"]?[group] as JsonObject ?? []).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));

    /// <summary>True when the package ships the container file.</summary>
    public static bool ContainerExists(string kind, string key, string? folder = null) => ApartIn(folder ?? Folder).ContainsKey((kind, key));

    /// <summary>Every shipped definition of the kind, in key order.</summary>
    public static IReadOnlyList<ShippedFileDefinition> All(string kind, string? folder = null)
        => folder is null || folder == Folder ? Once(OfKind, kind, k => AllIn(Folder, k)) : AllIn(folder, kind);

    private static IReadOnlyList<ShippedFileDefinition> AllIn(string folder, string kind)
        => ShippedDefinitionFiles.OfKind(folder, kind).Select(d => Drawn(d, folder)).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();

    /// <summary>The kinds the package ships (the old kind folders and the kinds the containers hold or flatten to).</summary>
    public static IReadOnlyList<string> Kinds(string? folder = null)
    {
        var root = folder ?? Folder;
        var kinds = Directory.GetDirectories(root).Select(Path.GetFileName).OfType<string>()
            .Where(k => PEMS.Application.Definitions.DefinitionSections.IsContainerKind(k) ? ShippedDefinitionFiles.OfKind(root, k).Count > 0
                : Directory.EnumerateFiles(Path.Combine(root, k), "*.json", SearchOption.AllDirectories).Any());
        return kinds.Concat(ShippedDefinitionFiles.Held(root).Select(d => d.Kind)).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
    }
}
