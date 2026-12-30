using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.UI.Abstractions;
using PEMS.UI.Manifest;

namespace PEMS.Web.Definitions;

// The generic definition editor.

/// <summary>The addresses of the editor: open a part, the form that edits a value of a given type (a fa/en text side by side, a single value, or the inputs of
/// a part), and its JSON.</summary>
public static class DefinitionEditorLinks
{
    public static string Open(string reference, string pointer)
        => $"/p/definition-editor?ref={Uri.EscapeDataString(reference)}&pointer={Uri.EscapeDataString(pointer)}";

    /// <summary>The form for a value of <paramref name="type"/> at <paramref name="pointer"/>; <paramref name="back"/> is the pointer the editor returns to
    /// after saving.</summary>
    public static string Edit(string reference, string pointer, string type, string back)
    {
        var form = type switch
        {
            DefinitionValueTypes.Texts => "designer-set-text",
            DefinitionValueTypes.Text or DefinitionValueTypes.Number or DefinitionValueTypes.YesNo or DefinitionValueTypes.Empty => "designer-set-scalar",
            _ => "designer-part"
        };
        var typed = form == "designer-set-scalar" ? "&type=" + Uri.EscapeDataString(type) : "";
        return $"/f/{form}?ref={Uri.EscapeDataString(reference)}&pointer={Uri.EscapeDataString(pointer)}&back={Uri.EscapeDataString(back)}{typed}";
    }

    /// <summary>The definition as it will look, with sample rows; with <paramref name="set"/> every draft of that change set counts.</summary>
    public static string Preview(string reference, int? set = null)
        => $"/preview/definition?ref={Uri.EscapeDataString(reference)}{(set is null ? "" : $"&set={set}")}";

    /// <summary>The form that shows a part as the JSON it is stored as.</summary>
    public static string Json(string reference, string pointer, string back)
        => $"/f/designer-set-value?ref={Uri.EscapeDataString(reference)}&pointer={Uri.EscapeDataString(pointer)}&back={Uri.EscapeDataString(back)}";
}

/// <summary>Reads the payload the editor works on: the open draft of <c>appKey:kind:key</c>, otherwise its published version.</summary>
public static class DefinitionEditorPayload
{
    /// <summary>The definition as the engines get it, also one a stored container holds: its old document in the container's open draft, otherwise in its
    /// published version. Found by <see cref="ServedDefinitions"/>, the lookup the designers and the workbench change it by, so a row of the editor shows the
    /// value its form opens and replaces.</summary>
    public static async Task<(ServedDefinition? Served, ServedPayload? Payload)> LoadAsync(IDefinitionService definitions, string reference,
        CancellationToken ct)
        => await ServedDefinitions.FindAsync(definitions, reference, ct: ct) is { } served
            ? (served, await ServedDefinitions.CurrentAsync(definitions, served, ct)) : (null, null);

    /// <summary>The page the grid asks of finished rows: searched, filtered and sorted. The definition and its place are read by the source itself.</summary>
    internal static (IReadOnlyList<object> Items, int Total) Page(List<object> rows, GridDataRequest request)
        => GridRows.Page(rows.Cast<IDictionary<string, object?>>(), request.Grid, Asked);

    private static readonly HashSet<string> Asked = new(StringComparer.OrdinalIgnoreCase) { "ref", "pointer" };

    public static JsonNode? Parse(string? payload)
    {
        if (payload is null) return null;
        try { return JsonNode.Parse(payload); } catch (JsonException) { return null; }
    }
}

/// <summary>The properties a kind expects at a pointer of one definition, filters <c>ref</c> (appKey:kind:key) and <c>pointer</c> (default the root).</summary>
// The kinds are read from the request scope, never taken in the constructor: DataSourceDefinitionPart takes every IGridDataProvider, so a provider that took
// the kinds would make a cycle.
public sealed class DefinitionSchemaGridProvider(IServiceScopeFactory scopes,
    ComponentManifestCatalog? catalog = null) : DefinitionHandler("definition-schema"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        var pointer = WorkbenchRows.FilterValue(request, "pointer");
        if (pointer.Length == 0) pointer = "/";
        using var scope = scopes.CreateScope();
        if (await PartSchema.ReadAsync(scope.ServiceProvider, catalog, reference, pointer, request.Culture, ct) is not { } part) return ([], 0);

        var rows = Rows(reference, pointer, part.Node, part.Properties, part.Fixed);
        return DefinitionEditorPayload.Page(rows, request);
    }

    /// <summary>The rows of the schema at a node: for an object one row per expected property with its pointer and edit link; for a list the properties of its
    /// items, without links.</summary>
    public static List<object> Rows(string reference, string pointer, JsonNode? node, IReadOnlyList<SchemaProperty> properties, ReadOnlyPlaces? places = null)
    {
        var target = node as JsonObject;
        return properties.Select(p =>
        {
            var at = target is null ? "" : JsonPointer.Append(pointer, p.Name);
            var present = target?.ContainsKey(p.Name) == true;
            var type = present ? DefinitionValueTypes.Of(target![p.Name]) : p.Type;
            var reason = at.Length == 0 ? null : places?.At(at)?.Reason();
            return (object)new Dictionary<string, object?>
            {
                ["rowId"] = reference + "|" + pointer + "|" + p.Name,
                ["name"] = p.Name, ["title"] = DefaultTexts.In(InputName(p.Name), IsPersian ? "fa" : "en"), ["type"] = p.Type, ["required"] = p.Required, ["present"] = present,
                ["seen"] = p.Seen > 0 ? $"{p.Present}/{p.Seen}" : "", ["examples"] = string.Join(" | ", p.Examples),
                ["description"] = string.Join(" ", new[] { p.Description, reason }.Where(t => !string.IsNullOrEmpty(t))), ["source"] = p.Source,
                ["pointer"] = at, ["editUrl"] = at.Length == 0 || reason is not null ? "" : DefinitionEditorLinks.Edit(reference, at, type, pointer),
                ["openUrl"] = at.Length > 0 && type is DefinitionValueTypes.Object or DefinitionValueTypes.List ? DefinitionEditorLinks.Open(reference, at) : ""
            };
        }).ToList();
    }
}

/// <summary>Every finding of the kind's validator for a payload, with its JSON Pointer.</summary>
public static class DefinitionEditorProblems
{
    /// <summary>What the checker of a part says of its document; of a whole definition (<paramref name="stored"/>), what the checkers of all its parts
    /// say.</summary>
    public static IReadOnlyList<DefinitionFieldError> Of(IServiceProvider services, string kind, string payload, bool stored = false)
    {
        var kinds = services.GetServices<IDefinitionPart>().ToDictionary(k => k.Key, StringComparer.Ordinal);
        var limits = services.GetService<DefinitionLimits>() ?? new DefinitionLimits();
        try
        {
            if (stored) return DefinitionMembers.ContainerErrors(kind, payload, kinds, limits);
            return kinds.TryGetValue(kind, out var validator) ? validator.Validate(payload, limits)
                : [new DefinitionFieldError("/", "unknown-kind", "Def_Err_UnknownKind", $"The kind '{kind}' is not registered.")];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            return [new DefinitionFieldError("/", "invalid", "Def_Err_Invalid", e.Message)];
        }
    }

    /// <summary>The findings of the kind's validator, then those of the keyed checks of the kind (<see cref="IDefinitionKeyedCheck"/>: the fields of a screen
    /// against its model).</summary>
    public static async Task<IReadOnlyList<DefinitionFieldError>> OfAsync(IServiceProvider services, DefinitionSummary definition, string payload,
        CancellationToken ct, bool stored = false)
    {
        var problems = Of(services, definition.Kind, payload, stored).ToList();
        var checks = services.GetServices<IDefinitionKeyedCheck>().ToList();
        var (appKey, kind, key) = (definition.AppKey, definition.Kind, definition.Key);
        problems.AddRange(stored ? await DefinitionMembers.KeyedErrorsAsync(appKey, kind, key, payload, checks, ct)
            : await DefinitionMembers.PartErrorsAsync(appKey, kind, key, payload, checks, ct));
        return problems;
    }

    /// <summary>The definition of a reference as the editor works on it and everything validate and publish refuse in it; null when there is none.</summary>
    public static async Task<(ServedDefinition Served, ServedPayload Version,
        string Text, List<DefinitionFieldError> Problems)?> FindAsync(IServiceProvider services, string reference, CancellationToken ct)
    {
        var definitions = services.GetRequiredService<IDefinitionService>();
        var (served, version) = await DefinitionEditorPayload.LoadAsync(definitions, reference, ct);
        if (served is null || version?.OwnJson is not { } document) return null;
        // every part of a page of the editor asks this of the same draft: checked once, and again some seconds later, as another definition may have changed
        var memory = services.GetService<IMemoryCache>();
        var asked = (typeof(DefinitionEditorProblems), reference, served.Row.PublishedVersion, version.RowPayload);
        if (memory?.Get<List<DefinitionFieldError>>(asked) is not { } problems)
        {
            problems = await ProblemsAsync(services, definitions, served, version, document, ct);
            memory?.Set(asked, problems, TimeSpan.FromSeconds(10));
        }
        return (served, version, document, [.. problems]);
    }

    private static async Task<List<DefinitionFieldError>> ProblemsAsync(IServiceProvider services, IDefinitionService definitions, ServedDefinition served,
        ServedPayload version, string document, CancellationToken ct)
    {
        var problems = (served.IsMember ? await OfAsync(services, served.Summary, document, ct)
            : await OfAsync(services, served.Row, version.RowPayload, ct, stored: true)).ToList();
        // and what only a draft is refused for: what nothing reads in it, what it loses, changes or takes from another definition
        if (served.IsMember) return problems;
        problems = problems.Union((await definitions.CheckDraftAsync(served.Row.Id, ct: ct)).Errors ?? []).ToList();
        // and for what it names that is not there
        if (version.IsDraft && services.GetService<IDefinitionImpact>() is { } impact && ServedDefinitions.Parse(version.RowPayload) is { } root)
            problems.AddRange((await impact.PrecheckPublishAsync(served.Row.Id, ct)).Items.Where(i => i.Severity == "blocked")
                .Select(i => new DefinitionFieldError(PlaceOf(root, i.Path), "missing-reference", "Def_Err_UnknownField", i.Message, i.MessageFa)));
        return problems;
    }

    // a missing definition stands where the draft names it first; an address that was only made from the name of its part has no place
    private static string PlaceOf(JsonNode root, string path)
        => JsonPointer.Segments(path) is ["references", _, var key, ..] ? NamedAt(root, key, "") ?? "/" : path;

    private static string? NamedAt(JsonNode? node, string key, string at) => node switch
    {
        JsonObject o => o.Select(p => NamedAt(p.Value, key, JsonPointer.Append(at, p.Key))).FirstOrDefault(found => found is not null),
        JsonArray list => list.Select((item, i) => NamedAt(item, key, JsonPointer.Append(at, $"{i}"))).FirstOrDefault(found => found is not null),
        _ => JsonText.Str(node)?.Split('/', '?', '$', ':').Contains(key) == true ? at : null,
    };

    /// <summary>A pointer of a finding as the editor shows it: an empty pointer is the root.</summary>
    public static string Normalize(string pointer) => string.IsNullOrEmpty(pointer) ? "/" : pointer;
}

/// <summary>Every problem of one definition by pointer, filter <c>ref</c> (appKey:kind:key): the findings of the kind's validator for the open draft (otherwise
/// the published version).</summary>
public sealed class DefinitionProblemsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-problems"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        using var scope = scopes.CreateScope();
        if (await DefinitionEditorProblems.FindAsync(scope.ServiceProvider, reference, ct) is not { } found) return ([], 0);
        var (served, version, document, problems) = found;
        var rows = Rows(reference, DefinitionEditorPayload.Parse(document), problems, served.IsMember ? null
            : new DefinitionPlaces(served.Row, version.RowPayload));
        return DefinitionEditorPayload.Page(rows, request);
    }

    public static List<object> Rows(string reference, JsonNode? root, IReadOnlyList<DefinitionFieldError> problems, DefinitionPlaces? places = null)
        => problems.Select((p, i) =>
        {
            var pointer = DefinitionEditorProblems.Normalize(p.Pointer);
            var (at, inside, document) = places?.MemberAt(pointer) ?? (reference, pointer, root);
            var parent = JsonPointer.Parent(inside);
            return (object)new Dictionary<string, object?>
            {
                ["rowId"] = reference + "|" + i, ["pointer"] = pointer, ["code"] = p.Code, ["message"] = p.In(IsPersian),
                ["openUrl"] = DefinitionEditorLinks.Open(at, parent), ["place"] = JsonPointer.Parent(pointer),
                ["where"] = string.Join(" › ", PartNames.Way(root, pointer, IsPersian).Select(p => p.Title)),
                ["editUrl"] = inside == "/" ? ""
                    : DefinitionEditorLinks.Edit(at, inside, DefinitionValueTypes.Of(JsonPointer.Resolve(document, inside)), parent)
            };
        }).ToList();
}

/// <summary>From a pointer into a container's payload to the reference and pointer under which the editor shows that part.</summary>
public sealed class DefinitionPlaces(DefinitionSummary row, string? payloadJson)
{
    private readonly IReadOnlyList<SectionedDefinition> _held = ServedDefinitions.Parse(payloadJson) is { } root
        ? DefinitionSections.Expand(row.Kind, row.Key, root).Definitions : [];

    // the workflow of a model or the screen of a module the place is in, as if it were stored alone
    private (DefinitionPlaces Places, string Reference, string Pointer)? Inner(string pointer)
        => _held.FirstOrDefault(d => d.Nest is { } n && (pointer == n.Entry || pointer.StartsWith(n.Entry + "/", StringComparison.Ordinal)))?.Nest is { } nest
            ? (new(row with { Kind = nest.Kind, Key = nest.Key }, JsonPointer.Resolve(ServedDefinitions.Parse(payloadJson), nest.At)?.ToJsonString()),
                $"{row.AppKey}:{nest.Kind}:{nest.Key}", pointer.StartsWith(nest.At + "/", StringComparison.Ordinal) ? pointer[nest.At.Length..] : "/") : null;

    /// <summary>The member that holds the pointer, the pointer inside it and its document; null when no member does (a finding in the head already has the old
    /// document's pointer).</summary>
    public (string Reference, string Pointer, JsonNode? Payload)? MemberAt(string pointer)
        => Inner(pointer) is { } inner ? inner.Places.MemberAt(inner.Pointer) ?? HeadAt(inner)
            : _held.FirstOrDefault(d => d is { Own: false, Nest: null } && (pointer == d.Pointer || pointer.StartsWith(d.Pointer + "/", StringComparison.Ordinal))) is { } member
            // a module menu's places are translated
            ? (Reference(member), DefinitionEditorProblems.Normalize(member.Inside(pointer)), DefinitionEditorPayload.Parse(member.PayloadJson)) : null;

    private static (string Reference, string Pointer, JsonNode? Payload) HeadAt((DefinitionPlaces Places, string Reference, string Pointer) inner)
    {
        var at = inner.Places.StoredAt(inner.Reference, inner.Pointer);
        return (at.Reference, at.Pointer, DefinitionEditorPayload.Parse(inner.Places._held.FirstOrDefault(d => d.Own)?.PayloadJson));
    }

    /// <summary>Where the editor opens a part of the container as it is stored: in a member, in the head's old document, or at the root of what is
    /// nearest.</summary>
    public (string Reference, string Pointer) StoredAt(string reference, string pointer)
    {
        if (_held.Count == 0) return (reference, pointer);
        if (Inner(pointer) is { } nested) return nested.Places.StoredAt(nested.Reference, nested.Pointer);
        if (MemberAt(pointer) is { } inside) return (inside.Reference, inside.Pointer);
        var parts = JsonPointer.Segments(pointer);
        // its title or description
        if (parts.Count > 1 && _held.FirstOrDefault(d => d is { Own: false, Nest: null }
            && d.Pointer.StartsWith(JsonPointer.Of(parts.Take(2)) + "/", StringComparison.Ordinal)) is { } entry) return (Reference(entry), "/");
        if (_held.FirstOrDefault(d => d is { Own: true, Nest: null }) is not { } head || parts.Count == 0) return (reference, "/");
        var rows = DefinitionSections.Heads[head.Kind];
        if (rows is null) return (reference, parts[0] == row.Kind ? JsonPointer.Of(parts.Skip(1)) : "/");   // a screen's section is the old document itself
        foreach (var (name, place) in rows.OrderBy(r => r.Value.Property is null))
            if (place.Section == parts[0] && (place.Property is null || (parts.Count > 1 && place.Property == parts[1])))
                return (reference, JsonPointer.Of(parts.Skip(place.Property is null ? 1 : 2).Prepend(name)));
        return (reference, "/");
    }

    private string Reference(SectionedDefinition held) => $"{held.AppKey ?? row.AppKey}:{held.Kind}:{held.Key}";
}

/// <summary>The difference between the published version of a shipped definition and the payload the product ships (over
/// <see cref="IDefinitionService.GetUpstreamAsync"/>), filter <c>ref</c>.</summary>
public sealed class DefinitionUpstreamGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-upstream"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        using var scope = scopes.CreateScope();
        var definitions = scope.ServiceProvider.GetRequiredService<IDefinitionService>();
        if (await ServedDefinitions.FindAsync(definitions, reference, drafts: false, ct) is not { } served) return ([], 0);
        var upstream = served.IsMember ? await definitions.GetHeldUpstreamAsync(served.Held!, ct) : await definitions.GetUpstreamAsync(served.Row.Id, ct);
        if (!upstream.Success) return ([], 0);
        // a container's own row is reset as a whole, so it shows every difference; a part of another definition is opened under that definition's reference
        var places = served.Held is { SameRow: true }
            ? new DefinitionPlaces(served.Row, (await ServedDefinitions.PublishedAsync(definitions, served.Row, ct))?.PayloadJson) : null;
        var rows = Rows(reference, upstream.Value!, places);
        return DefinitionEditorPayload.Page(rows, request);
    }

    public static List<object> Rows(string reference, DefinitionUpstream upstream, DefinitionPlaces? places = null)
        => upstream.Diff.Select((d, i) => (object)new Dictionary<string, object?>
        {
            ["rowId"] = reference + "|" + i, ["pointer"] = DefinitionEditorProblems.Normalize(d.Pointer), ["change"] = d.Change, ["published"] = d.Published
                ?? "", ["shipped"] = d.Shipped ?? "",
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

/// <summary>The part of a component's options schema one group (settings or inputs) of a rendered component holds.</summary>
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
