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
    public static async Task<(DefinitionSummary? Definition, string? Payload, bool IsDraft)> LoadAsync(IDefinitionService definitions, string reference, CancellationToken ct)
    {
        var parts = reference.Split(':', 3);
        if (parts.Length != 3) return (null, null, false);
        var found = (await definitions.ListAsync(new DefinitionListQuery(parts[1], parts[0], parts[2], null, [], 1, 20), ct)).Items
            .FirstOrDefault(d => d.Kind == parts[1] && d.Key == parts[2] && d.AppKey == parts[0]);
        if (found is null) return (null, null, false);
        var draft = await definitions.GetDraftAsync(found.Id, ct);
        if (draft.Success) return (found, draft.Value!.PayloadJson, true);
        if (found.PublishedVersion is { } v && (await definitions.GetVersionAsync(found.Id, v, ct)) is { Success: true } published) return (found, published.Value!.PayloadJson, false);
        return (found, null, false);
    }

    /// <summary>
    /// SCRUM-1316: as <see cref="LoadAsync"/>, for an old key a stored container holds (a member, or a head kept under another key): the container's open draft, otherwise its published
    /// version, given back as the old document, with the container's summary under the old kind and key (the designers edit it inside its container, SCRUM-1315).
    /// </summary>
    public static async Task<(DefinitionSummary? Definition, string? Payload, bool IsDraft)> LoadServedAsync(IDefinitionService definitions, string reference, CancellationToken ct)
    {
        if (await HeldAsync(definitions, reference, ct) is { } held)
        {
            var (container, payload, isDraft) = await LoadAsync(definitions, $"{held.ContainerAppKey}:{held.ContainerKind}:{held.ContainerKey}", ct);
            if (container is not null)
                return (container with { Kind = held.Definition.Kind, Key = held.Definition.Key }, MemberOf(held, payload), isDraft);
        }
        return await LoadAsync(definitions, reference, ct);
    }

    /// <summary>SCRUM-1316: the old definition <c>appKey:kind:key</c> when a stored container holds it under another key or as a member; null for a row of its own.</summary>
    public static async Task<HeldDefinition?> HeldAsync(IDefinitionService definitions, string reference, CancellationToken ct)
    {
        var parts = reference.Split(':', 3);
        return parts.Length == 3 && parts[2].Length > 0 && await definitions.HolderAsync(parts[0], parts[1], parts[2], ct) is { SameRow: false } held ? held : null;
    }

    /// <summary>SCRUM-1316: the old document <paramref name="held"/> inside the container payload <paramref name="payload"/>; the payload itself when it is not sectioned.</summary>
    private static string? MemberOf(HeldDefinition held, string? payload)
    {
        if (Parse(payload) is not JsonObject root) return payload;
        if (!DefinitionSections.IsSectioned(held.ContainerKind, root)) return payload;
        return DefinitionSections.Locate(held.ContainerKind, held.ContainerKey, root, held.Definition.Kind, held.Definition.Key)?.PayloadJson;
    }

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
        var (found, payload, _) = await DefinitionEditorPayload.LoadServedAsync(scope.ServiceProvider.GetRequiredService<IDefinitionService>(), reference, ct);   // SCRUM-1316
        if (found is null) return ([], 0);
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
            var declared = scope.ServiceProvider.GetServices<IDefinitionKind>().OfType<IDefinitionKindSchema>().FirstOrDefault(k => k.Key == found.Kind)?.Schema;
            properties = DefinitionSchemas.Merge(DefinitionSchemas.FromSchema(declared, pointer),
                DefinitionSchemas.Infer(examples.Select(DefinitionEditorPayload.Parse).Append(current), pointer));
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
/// code, message, openUrl (the editor at the part that holds the problem) and editUrl (the form for the value at the pointer).
/// </summary>
public sealed class DefinitionProblemsGridProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public string Key => "definition-problems";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        using var scope = scopes.CreateScope();
        var (found, payload, _) = await DefinitionEditorPayload.LoadServedAsync(scope.ServiceProvider.GetRequiredService<IDefinitionService>(), reference, ct);   // SCRUM-1316
        if (found is null || payload is null) return ([], 0);
        var rows = Rows(reference, DefinitionEditorPayload.Parse(payload), await DefinitionEditorProblems.OfAsync(scope.ServiceProvider, found, payload, ct));
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    public static List<object> Rows(string reference, JsonNode? root, IReadOnlyList<DefinitionFieldError> problems)
        => problems.Select((p, i) =>
        {
            var pointer = DefinitionEditorProblems.Normalize(p.Pointer);
            var parent = JsonPointer.Parent(pointer);
            return (object)new Dictionary<string, object?>
            {
                ["rowId"] = reference + "|" + i, ["pointer"] = pointer, ["code"] = p.Code, ["message"] = p.Message,
                ["openUrl"] = DefinitionEditorLinks.Open(reference, parent),
                ["editUrl"] = pointer == "/" ? "" : DefinitionEditorLinks.Edit(reference, pointer, DefinitionValueTypes.Of(JsonPointer.Resolve(root, pointer)), parent)
            };
        }).ToList();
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
        DefinitionOutcome<DefinitionUpstream> upstream;
        if (await DefinitionEditorPayload.HeldAsync(definitions, reference, ct) is { } held) upstream = await definitions.GetHeldUpstreamAsync(held, ct);
        else
        {
            var (found, _, _) = await DefinitionEditorPayload.LoadAsync(definitions, reference, ct);
            if (found is null) return ([], 0);
            upstream = await definitions.GetUpstreamAsync(found.Id, ct);
        }
        if (!upstream.Success) return ([], 0);
        var rows = Rows(reference, upstream.Value!);
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    public static List<object> Rows(string reference, DefinitionUpstream upstream)
        => upstream.Diff.Select((d, i) => (object)new Dictionary<string, object?>
        {
            ["rowId"] = reference + "|" + i, ["pointer"] = DefinitionEditorProblems.Normalize(d.Pointer), ["change"] = d.Change, ["published"] = d.Published ?? "", ["shipped"] = d.Shipped ?? "",
            ["customized"] = upstream.Customized, ["upstreamChanged"] = upstream.UpstreamChanged, ["shippedVersion"] = upstream.ShippedVersion,
            ["basedOnShippedVersion"] = upstream.BasedOnShippedVersion, ["publishedVersion"] = upstream.PublishedVersion, ["truncated"] = upstream.Truncated,
            ["openUrl"] = DefinitionEditorLinks.Open(reference, JsonPointer.Parent(DefinitionEditorProblems.Normalize(d.Pointer)))
        }).ToList();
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
