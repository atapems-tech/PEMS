using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Manifest;

namespace PEMS.Web.Definitions;

// SCRUM-1199..1202: the generic definition editor. One stored page (definition-editor) shows any definition of any kind at a JSON Pointer; these providers only shape rows,
// the kinds' schemas and validators decide what is expected and what is wrong. No kind, module or screen is named here.

/// <summary>The addresses of the editor: open a part, and the form that edits a value of a given type (a fa/en text side by side, a single value, or JSON for an object or a list).</summary>
public static class DefinitionEditorLinks
{
    public static string Open(string reference, string pointer)
        => $"/p/definition-editor?ref={Uri.EscapeDataString(reference)}&pointer={Uri.EscapeDataString(pointer)}";

    /// <summary>The form for a value of <paramref name="type"/> at <paramref name="pointer"/>; <paramref name="back"/> is the pointer the editor returns to after saving.</summary>
    public static string Edit(string reference, string pointer, string type, string back)
    {
        var form = type switch
        {
            DefinitionValueTypes.Texts => "designer-set-text",
            DefinitionValueTypes.Text or DefinitionValueTypes.Number or DefinitionValueTypes.YesNo or DefinitionValueTypes.Empty => "designer-set-scalar",
            _ => "designer-set-value"
        };
        var typed = form == "designer-set-scalar" ? "&type=" + Uri.EscapeDataString(type) : "";
        return $"/f/{form}?ref={Uri.EscapeDataString(reference)}&pointer={Uri.EscapeDataString(pointer)}&back={Uri.EscapeDataString(back)}{typed}";
    }
}

/// <summary>Reads the payload the editor works on: the open draft of <c>appKey:kind:key</c>, otherwise its published version.</summary>
public static class DefinitionEditorPayload
{
    /// <summary>
    /// SCRUM-1316: the definition as the engines get it, also one a stored container holds: its old document in the container's open draft, otherwise in its published version. SCRUM-767: found by
    /// <see cref="ServedDefinitions"/>, the lookup the designers and the workbench change it by, so a row of the editor shows the value its form opens and replaces.
    /// </summary>
    public static async Task<(ServedDefinition? Served, ServedPayload? Payload)> LoadAsync(IDefinitionService definitions, string reference, CancellationToken ct)
        => await ServedDefinitions.FindAsync(definitions, reference, ct: ct) is { } served ? (served, await ServedDefinitions.CurrentAsync(definitions, served, ct)) : (null, null);

    public static JsonNode? Parse(string? payload)
    {
        if (payload is null) return null;
        try { return JsonNode.Parse(payload); } catch (JsonException) { return null; }
    }
}

/// <summary>
/// The properties a kind expects at a pointer of one definition (SCRUM-1199), filters <c>ref</c> (appKey:kind:key) and <c>pointer</c> (default the root). The schema is the kind's declared one
/// (<see cref="IDefinitionKindSchema"/>) merged with one inferred from the kind's published definitions; under the <c>options</c> of a component instance (an object with <c>component</c>)
/// it is the manifest of that component. Rows: name, type, required, present (in this definition), seen (present / parents), examples, description, source, pointer, editUrl.
/// </summary>
// The kinds are read from the request scope, never taken in the constructor: DataSourceDefinitionKind takes every IGridDataProvider, so a provider that took the kinds would make a cycle.
public sealed class DefinitionSchemaGridProvider(IServiceScopeFactory scopes, ComponentManifestCatalog? catalog = null) : IGridDataProvider
{
    /// <summary>How many published definitions of a kind the inference reads (the most recently changed first).</summary>
    public const int MaxExamples = 400;

    public string Key => "definition-schema";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        var pointer = WorkbenchRows.FilterValue(request, "pointer");
        if (pointer.Length == 0) pointer = "/";
        using var scope = scopes.CreateScope();
        var (served, version) = await DefinitionEditorPayload.LoadAsync(scope.ServiceProvider.GetRequiredService<IDefinitionService>(), reference, ct);
        if (served is null) return ([], 0);
        var (found, payload) = (served.Summary, version?.Document);
        var current = DefinitionEditorPayload.Parse(payload);

        IReadOnlyList<SchemaProperty> properties;
        if (ComponentOptions(current, pointer) is { } options)
            properties = DefinitionSchemas.Merge(options.Declared, DefinitionSchemas.Infer([options.Value], options.Under));
        else
        {
            var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
            // SCRUM-1316: a container is compared with the other containers of its kind; any other definition with the definitions of its kind as they are served, the ones the
            // stored containers give included (their own rows are archived)
            var examples = payload is not null && DefinitionSections.IsStoredContainer(found.Kind, payload)
                ? await db.Definitions.AsNoTracking()
                    .Where(d => d.Kind == found.Kind && d.PublishedVersionId != null)
                    .OrderByDescending(d => d.DefinitionId)
                    .Take(MaxExamples)
                    .Select(d => d.PublishedVersion!.PayloadJson)
                    .ToListAsync(ct)
                : (await PEMS.Persistence.Services.DefinitionStore.PublishedOfKindsAsync(db, await WorkbenchRows.SectionsAsync(scope.ServiceProvider, db, ct), [found.Kind], ct))
                    .Take(MaxExamples).Select(d => d.PayloadJson).ToList();
            // SCRUM-1358: a kind's own schema first; else the catalog (the sections of a stored container, or the old document its head gives back). The catalog also tells the keyed places
            // (every entry is an example) and the names by which the examples are narrowed to the parts like the edited one (the same handler, provider, type).
            var declared = scope.ServiceProvider.GetServices<IDefinitionKind>().OfType<IDefinitionKindSchema>().FirstOrDefault(k => k.Key == found.Kind)?.Schema;
            var root = declared ?? DefinitionCatalog.Root;
            declared ??= DefinitionCatalog.SchemaFor(found.Kind, current as JsonObject);
            properties = DefinitionSchemas.Merge(DefinitionSchemas.FromSchema(root, declared, pointer, request.Culture),
                DefinitionSchemas.Infer(examples.Select(DefinitionEditorPayload.Parse).Append(current), pointer, new InferOptions(declared, root, current, DefinitionCatalog.Discriminators)));
        }

        var rows = Rows(reference, pointer, JsonPointer.Resolve(current, pointer), properties);
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    /// <summary>The rows of the schema at a node: for an object one row per expected property with its pointer and edit link; for a list the properties of its items, without links.</summary>
    public static List<object> Rows(string reference, string pointer, JsonNode? node, IReadOnlyList<SchemaProperty> properties)
    {
        var target = node as JsonObject;
        return properties.Select(p =>
        {
            var at = target is null ? "" : JsonPointer.Append(pointer, p.Name);
            var present = target?.ContainsKey(p.Name) == true;
            var type = present ? DefinitionValueTypes.Of(target![p.Name]) : p.Type;
            return (object)new Dictionary<string, object?>
            {
                ["rowId"] = reference + "|" + pointer + "|" + p.Name,
                ["name"] = p.Name, ["type"] = p.Type, ["required"] = p.Required, ["present"] = present,
                ["seen"] = p.Seen > 0 ? $"{p.Present}/{p.Seen}" : "", ["examples"] = string.Join(" | ", p.Examples), ["description"] = p.Description ?? "", ["source"] = p.Source,
                ["pointer"] = at, ["editUrl"] = at.Length == 0 ? "" : DefinitionEditorLinks.Edit(reference, at, type, pointer)
            };
        }).ToList();
    }

    /// <summary>
    /// When the pointer is at or under the <c>options</c> of a component instance (an object whose <c>component</c> names a registered component), the manifest's properties at the rest of the pointer,
    /// the options value, and the rest of the pointer under the options. A component definition (<c>def:</c>) or an unknown key has no manifest here (null: the kind's schema is used).
    /// </summary>
    public (IReadOnlyList<SchemaProperty> Declared, JsonNode? Value, string Under)? ComponentOptions(JsonNode? payload, string pointer)
    {
        if (catalog is null) return null;
        var segments = JsonPointer.Segments(pointer);
        var node = payload;
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i] is PEMS.UI.Abstractions.ComponentSettings.SettingsKey or PEMS.UI.Abstractions.ComponentSettings.InputsKey && node is JsonObject instance && instance["component"] is JsonValue c && c.GetValueKind() == JsonValueKind.String
                && c.GetValue<string>() is { Length: > 0 } key && !ComponentTemplate.IsDefinitionRef(key))
            {
                ComponentManifest manifest;
                try { manifest = catalog.Get(key); }
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or ArgumentException) { return null; }
                var rest = JsonPointer.Of(segments.Skip(i + 1));
                // SCRUM-1217: the settings and the inputs are two groups, each with the part of the manifest schema it holds
                return (DefinitionSchemas.FromSchema(ManifestGroups.Of(manifest, segments[i]), rest), instance[segments[i]], rest);
            }
            node = JsonPointer.Resolve(node, JsonPointer.Of([segments[i]]));
        }
        return null;
    }
}

/// <summary>
/// Every finding of the kind's validator for a payload (SCRUM-1200), with its JSON Pointer; a kind that is not registered or a validator that fails answers one finding at the root.
/// SCRUM-1317: a stored container (model, flow, screen, module) is checked as the store checks it on publish (<see cref="DefinitionMembers.ContainerErrors"/>), not by its kind's flat shape.
/// </summary>
public static class DefinitionEditorProblems
{
    public static IReadOnlyList<DefinitionFieldError> Of(IServiceProvider services, string kind, string payload)
    {
        var kinds = services.GetServices<IDefinitionKind>().ToDictionary(k => k.Key, StringComparer.Ordinal);
        var limits = services.GetService<DefinitionLimits>() ?? new DefinitionLimits();
        try
        {
            if (DefinitionMembers.ContainerErrors(kind, payload, kinds, limits) is { } errors) return errors;
            return kinds.TryGetValue(kind, out var validator) ? validator.Validate(payload, limits)
                : [new DefinitionFieldError("/", "unknown-kind", "Def_Err_UnknownKind", $"The kind '{kind}' is not registered.")];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            return [new DefinitionFieldError("/", "invalid", "Def_Err_Invalid", e.Message)];
        }
    }

    /// <summary>
    /// SCRUM-1259: the findings of the kind's validator, then those of the keyed checks of the kind (<see cref="IDefinitionKeyedCheck"/>: the fields of a screen against its model);
    /// SCRUM-1317: of every definition a container gives, as the store asks them (<see cref="DefinitionMembers.KeyedErrorsAsync"/>).
    /// </summary>
    public static async Task<IReadOnlyList<DefinitionFieldError>> OfAsync(IServiceProvider services, DefinitionSummary definition, string payload, CancellationToken ct)
    {
        var problems = Of(services, definition.Kind, payload).ToList();
        problems.AddRange(await DefinitionMembers.KeyedErrorsAsync(definition.AppKey, definition.Kind, definition.Key, payload, services.GetServices<IDefinitionKeyedCheck>().ToList(), ct));
        return problems;
    }

    /// <summary>A pointer of a finding as the editor shows it: an empty pointer is the root.</summary>
    public static string Normalize(string pointer) => string.IsNullOrEmpty(pointer) ? "/" : pointer;
}

/// <summary>
/// Every problem of one definition by pointer (SCRUM-1200), filter <c>ref</c> (appKey:kind:key): the findings of the kind's validator for the open draft (otherwise the published version). Rows: rowId, pointer,
/// code, message, openUrl (the editor at the part that holds the problem) and editUrl (the form for the value at the pointer). SCRUM-767: a container shows the problems of everything it holds (its
/// publish is refused for any of them); one inside another definition is opened under that definition's own reference.
/// </summary>
public sealed class DefinitionProblemsGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "definition-problems";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        using var scope = scopes.CreateScope();
        var (served, version) = await DefinitionEditorPayload.LoadAsync(scope.ServiceProvider.GetRequiredService<IDefinitionService>(), reference, ct);
        if (served is null || version?.Document is not { } document) return ([], 0);
        var problems = (await DefinitionEditorProblems.OfAsync(scope.ServiceProvider, served.Summary, served.IsMember ? document : version.RowPayload, ct)).ToList();
        // SCRUM-1250 (N5): what nothing reads in a container, as validate and publish tell it (against the published version, so a row already stored shows nothing new)
        if (!served.IsMember && version.RowPayload is { } rowPayload)
            problems.AddRange(PEMS.Persistence.Services.DefinitionService.UnreadErrors(served.Row.Kind, rowPayload,
                (await ServedDefinitions.PublishedAsync(scope.ServiceProvider.GetRequiredService<IDefinitionService>(), served.Row, ct))?.PayloadJson));
        var rows = Rows(reference, DefinitionEditorPayload.Parse(document), problems, served.IsMember ? null : new DefinitionPlaces(served.Row, version.RowPayload));
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    public static List<object> Rows(string reference, JsonNode? root, IReadOnlyList<DefinitionFieldError> problems, DefinitionPlaces? places = null)
        => problems.Select((p, i) =>
        {
            var pointer = DefinitionEditorProblems.Normalize(p.Pointer);
            var (at, inside, document) = places?.MemberAt(pointer) ?? (reference, pointer, root);
            var parent = JsonPointer.Parent(inside);
            return (object)new Dictionary<string, object?>
            {
                ["rowId"] = reference + "|" + i, ["pointer"] = pointer, ["code"] = p.Code, ["message"] = p.Message,
                ["openUrl"] = DefinitionEditorLinks.Open(at, parent),
                ["editUrl"] = inside == "/" ? "" : DefinitionEditorLinks.Edit(at, inside, DefinitionValueTypes.Of(JsonPointer.Resolve(document, inside)), parent)
            };
        }).ToList();
}

/// <summary>
/// SCRUM-767: from a pointer into a container's payload to the reference and pointer under which the editor shows that part: a definition the container holds is opened by its own reference, and the
/// head's sections are the old document of the container's own reference (<see cref="DefinitionSections.Heads"/>). A payload that is not a sectioned container has no places: its pointers are its own.
/// </summary>
public sealed class DefinitionPlaces(DefinitionSummary row, string? payloadJson)
{
    private readonly IReadOnlyList<SectionedDefinition> _held = ServedDefinitions.Parse(payloadJson) is { } root && DefinitionSections.IsSectioned(row.Kind, root)
        ? DefinitionSections.Expand(row.Kind, row.Key, root).Definitions : [];

    /// <summary>The member that holds the pointer, the pointer inside it and its document; null when no member does (a finding in the head already has the old document's pointer).</summary>
    public (string Reference, string Pointer, JsonNode? Document)? MemberAt(string pointer)
        => _held.FirstOrDefault(d => !d.Own && (pointer == d.Pointer || pointer.StartsWith(d.Pointer + "/", StringComparison.Ordinal))) is { } member
            ? (Reference(member), DefinitionEditorProblems.Normalize(member.Inside(pointer)), DefinitionEditorPayload.Parse(member.PayloadJson)) : null;   // SCRUM-1250: a module menu's places are translated

    /// <summary>Where the editor opens a part of the container as it is stored: in a member, in the head's old document, or at the root of what is nearest.</summary>
    public (string Reference, string Pointer) StoredAt(string reference, string pointer)
    {
        if (_held.Count == 0) return (reference, pointer);
        if (MemberAt(pointer) is { } inside) return (inside.Reference, inside.Pointer);
        var parts = JsonPointer.Segments(pointer);
        if (parts.Count > 1 && _held.FirstOrDefault(d => !d.Own && d.Pointer.StartsWith(JsonPointer.Of(parts.Take(2)) + "/", StringComparison.Ordinal)) is { } entry) return (Reference(entry), "/");   // its title or description
        if (_held.FirstOrDefault(d => d.Own) is not { } head || parts.Count == 0) return (reference, "/");
        var rows = DefinitionSections.Heads[head.Kind];
        if (rows is null) return (reference, parts[0] == row.Kind ? JsonPointer.Of(parts.Skip(1)) : "/");   // a screen's section is the old document itself
        foreach (var (name, place) in rows.OrderBy(r => r.Value.Property is null))
            if (place.Section == parts[0] && (place.Property is null || (parts.Count > 1 && place.Property == parts[1])))
                return (reference, JsonPointer.Of(parts.Skip(place.Property is null ? 1 : 2).Prepend(name)));
        return (reference, "/");
    }

    private string Reference(SectionedDefinition held) => $"{held.AppKey ?? row.AppKey}:{held.Kind}:{held.Key}";
}

/// <summary>
/// The difference between the published version of a shipped definition and the payload the product ships (SCRUM-1201, over <see cref="IDefinitionService.GetUpstreamAsync"/>, SCRUM-448), filter <c>ref</c>.
/// Rows: rowId, pointer, change, published, shipped, and for the definition customized, upstreamChanged, shippedVersion, basedOnShippedVersion, publishedVersion, truncated, openUrl. A definition the product
/// does not ship, or one with nothing different, has no rows. SCRUM-1317: an old definition a stored container holds shows the difference of that member between the container's published
/// and shipped versions (<see cref="IDefinitionService.GetHeldUpstreamAsync"/>; its own row is archived), with pointers into the old document, which the editor opens by the same reference.
/// </summary>
public sealed class DefinitionUpstreamGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "definition-upstream";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        using var scope = scopes.CreateScope();
        var definitions = scope.ServiceProvider.GetRequiredService<IDefinitionService>();
        if (await ServedDefinitions.FindAsync(definitions, reference, drafts: false, ct) is not { } served) return ([], 0);
        var upstream = served.IsMember ? await definitions.GetHeldUpstreamAsync(served.Held!, ct) : await definitions.GetUpstreamAsync(served.Row.Id, ct);
        if (!upstream.Success) return ([], 0);
        // SCRUM-767: a container's own row is reset as a whole, so it shows every difference; a part of another definition is opened under that definition's reference
        var places = served.Held is { SameRow: true } ? new DefinitionPlaces(served.Row, (await ServedDefinitions.PublishedAsync(definitions, served.Row, ct))?.PayloadJson) : null;
        var rows = Rows(reference, upstream.Value!, places);
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    public static List<object> Rows(string reference, DefinitionUpstream upstream, DefinitionPlaces? places = null)
        => upstream.Diff.Select((d, i) => (object)new Dictionary<string, object?>
        {
            ["rowId"] = reference + "|" + i, ["pointer"] = DefinitionEditorProblems.Normalize(d.Pointer), ["change"] = d.Change, ["published"] = d.Published ?? "", ["shipped"] = d.Shipped ?? "",
            ["customized"] = upstream.Customized, ["upstreamChanged"] = upstream.UpstreamChanged, ["shippedVersion"] = upstream.ShippedVersion,
            ["basedOnShippedVersion"] = upstream.BasedOnShippedVersion, ["publishedVersion"] = upstream.PublishedVersion, ["truncated"] = upstream.Truncated,
            ["openUrl"] = OpenUrl(reference, DefinitionEditorProblems.Normalize(d.Pointer), places)
        }).ToList();

    private static string OpenUrl(string reference, string pointer, DefinitionPlaces? places)
    {
        var (at, inside) = places?.StoredAt(reference, pointer) ?? (reference, pointer);
        return DefinitionEditorLinks.Open(at, JsonPointer.Parent(inside));
    }
}

/// <summary>SCRUM-1217: the part of a component's options schema one group (settings or inputs) of a rendered component holds.</summary>
internal static class ManifestGroups
{
    public static JsonNode Of(ComponentManifest manifest, string group)
    {
        var names = (group == PEMS.UI.Abstractions.ComponentSettings.SettingsKey ? manifest.Settings : manifest.Inputs).ToHashSet(StringComparer.Ordinal);
        var schema = (JsonObject)manifest.Options.DeepClone();
        if (schema["properties"] is JsonObject properties)
            foreach (var name in properties.Select(p => p.Key).Where(n => !names.Contains(n)).ToList()) properties.Remove(name);
        if (schema["required"] is JsonArray required)
            foreach (var r in required.Where(r => r is null || !names.Contains((string)r!)).ToList()) required.Remove(r);
        return schema;
    }
}
