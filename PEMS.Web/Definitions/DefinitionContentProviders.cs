using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// What the definitions hold: their texts, their payload, the operations they call, the menu and the duties kept apart.

/// <summary>The texts the engines write themselves (<see cref="DefaultTexts"/>), one row each: <c>key</c>, <c>en</c> and <c>fa</c> as they are shown now, and
/// <c>changed</c>.</summary>
public sealed class DefinitionTextsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-texts"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        var changed = (await WorkbenchRows.SectionsAsync(services, services.GetRequiredService<PEMSDbContext>(), ct)).Texts;
        var rows = DefaultTexts.Keys.Select(key => (Key: key, Text: DefaultTexts.Text(key))).OrderBy(t => t.Key, StringComparer.Ordinal);
        return GridRows.Answer(rows.Select(t => new Dictionary<string, object?>
        {
            ["key"] = t.Key, ["en"] = DefaultTexts.In(t.Text, "en"), ["fa"] = DefaultTexts.In(t.Text, "fa"), ["changed"] = changed.ContainsKey(t.Key),
        }), request.Grid);
    }
}

/// <summary>Missing translations of published definitions: every language map (an object with <c>en</c> or <c>fa</c>) of a published form, page or menu whose
/// other language is empty or absent is one row, with the form that fills it in (<c>editUrl</c>).</summary>
public sealed class DefinitionTranslationsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-translations"), IGridDataProvider
{
    private static readonly string[] Languages = ["en", "fa"];

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var kind = WorkbenchRows.FilterValue(request, "kind");
        var published = (await WorkbenchRows.SectionsAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), ct))
            .OfKinds(kind == "" ? ["form", "page", "menu"] : [kind]);
        var rows = new List<Dictionary<string, object?>>();
        foreach (var d in published)
        {
            try
            {
                using var doc = JsonDocument.Parse(d.PayloadJson);
                var reference = $"{d.AppKey}:{d.Kind}:{d.Key}";
                Walk(doc.RootElement, "", (path, missing, shown) => rows.Add(new Dictionary<string, object?>
                {
                    ["rowId"] = $"{reference}|{path}|{missing}", ["kind"] = d.Kind, ["key"] = d.Key, ["path"] = path, ["missing"] = missing, ["shown"] = shown,
                    ["editUrl"] = DefinitionEditorLinks.Edit(reference, path, DefinitionValueTypes.Texts, JsonPointer.Parent(path)),
                }));
            }
            catch (JsonException) { }
        }
        return GridRows.Answer(rows, request.Grid, "kind");
    }

    private static void Walk(JsonElement e, string path, Action<string, string, string> found)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            var isMap = e.EnumerateObject().Any(p => Languages.Contains(p.Name)) && e.EnumerateObject().All(p => p.Value.ValueKind == JsonValueKind.String);
            if (isMap)
            {
                foreach (var lang in Languages)
                {
                    var has = e.TryGetProperty(lang, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString());
                    if (!has)
                    {
                        var other = Languages.First(l => l != lang);
                        found(path.Length == 0 ? "/" : path, lang, e.TryGetProperty(other, out var o) ? o.GetString() ?? "" : "");
                    }
                }
                return;
            }
            foreach (var p in e.EnumerateObject()) Walk(p.Value, path + "/" + p.Name, found);
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var item in e.EnumerateArray()) Walk(item, path + "/" + i++, found);
        }
    }
}

/// <summary>The parts of one definition as rows for the designers and the generic editor: filter <c>ref</c> (appKey:kind:key) and <c>pointer</c> (a JSON
/// Pointer to a list or an object, default /fields). The open draft is read when there is one, otherwise the published version.</summary>
public sealed class DefinitionPayloadGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-payload"), IGridDataProvider
{
    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        var pointer = WorkbenchRows.FilterValue(request, "pointer");
        if (pointer.Length == 0) pointer = "/fields";
        using var scope = scopes.CreateScope();
        var (served, version) = await DefinitionEditorPayload.LoadAsync(scope.ServiceProvider.GetRequiredService<IDefinitionService>(), reference, ct);
        if (served is null || version?.OwnJson is not { } document || DefinitionEditorPayload.Parse(document) is not { } root) return ([], 0);
        var problems = await DefinitionEditorProblems.OfAsync(scope.ServiceProvider, served.Summary, document, ct, stored: served.Held is null);
        var rows = Rows(reference, pointer, JsonPointer.Resolve(root, pointer), problems,
            at => DefinitionParts.ShortOf(served.Summary.Kind, root, at, served.Held is null) is not null, ReadOnlyPlaces.Of(served, version),
            request.Culture == "fa");
        // the sections of a definition come in the catalog's order, whatever order the row keeps them in (a name the catalog does not know comes last)
        if (JsonPointer.Segments(pointer).Count == 0 && served.Held is null
            && DefinitionCatalog.Sections.TryGetValue(served.Summary.Kind, out var order))
        {
            var places = order.Select((name, at) => (name, at)).ToDictionary(p => p.name, p => p.at, StringComparer.Ordinal);
            rows = rows.OrderBy(r => places.GetValueOrDefault((string)r["index"]!, int.MaxValue)).ToList();
        }
        return GridRows.Answer(rows, request.Grid, "ref", "pointer");
    }

    /// <summary>The rows of the node at <paramref name="pointer"/>: one per item of a list or property of an object; nothing for a single value. In a list
    /// <paramref name="shortens"/> tells, a plain text is a part written short (a column by its field alone), so it is edited as one.</summary>
    public static List<Dictionary<string, object?>> Rows(string reference, string pointer, JsonNode? node, IReadOnlyList<DefinitionFieldError> problems,
        Func<string, bool>? shortens = null, ReadOnlyPlaces? places = null, bool persian = false)
    {
        var rows = new List<Dictionary<string, object?>>();
        if (node is JsonArray array)
            for (var i = 0; i < array.Count; i++) rows.Add(Row(i.ToString(), array[i], reference, pointer, problems, shortens, places, persian));
        else if (node is JsonObject obj)
            foreach (var p in obj) rows.Add(Row(p.Key, p.Value, reference, pointer, problems, shortens, places, persian));
        return rows;
    }

    private static Dictionary<string, object?> Row(string index, JsonNode? item, string reference, string pointer,
        IReadOnlyList<DefinitionFieldError> problems, Func<string, bool>? shortens, ReadOnlyPlaces? places, bool persian)
    {
        string summary = item is JsonObject o
            ? (o["name"] ?? o["key"] ?? o["id"] ?? o["component"] ?? o["title"])?.ToString() ?? ""
            : item?.ToString() ?? "";
        var path = JsonPointer.Append(pointer, index);
        var type = DefinitionValueTypes.Of(item);
        var texts = type == DefinitionValueTypes.Texts ? (JsonObject)item! : null;
        // a list of parts is opened, not edited as a whole; a part written short is edited as a part
        var part = type == DefinitionValueTypes.List ? !DefinitionParts.IsPlain(item) || shortens?.Invoke(path) == true : type == DefinitionValueTypes.Text
            && shortens?.Invoke(path) == true;
        var reason = places?.At(path)?.Reason();
        var problem = problems.FirstOrDefault(p => p.Pointer == path || p.Pointer.StartsWith(path + "/", StringComparison.Ordinal));
        return new Dictionary<string, object?>
        {
            ["rowId"] = reference + "|" + pointer + "|" + index, ["index"] = index, ["summary"] = summary, ["json"] = item?.ToJsonString() ?? "null",
            ["path"] = path, ["type"] = type,
            ["en"] = texts?["en"]?.GetValue<string>() ?? "", ["fa"] = texts?["fa"]?.GetValue<string>() ?? "",
            ["problem"] = problem is null ? "" : (problem.Pointer == path ? problem.In(persian) : $"{problem.Pointer}: {problem.In(persian)}"),
            ["openUrl"] = type is DefinitionValueTypes.Object or DefinitionValueTypes.List ? DefinitionEditorLinks.Open(reference, path) : "",
            ["editUrl"] = reason is not null || part && type == DefinitionValueTypes.List ? ""
                : DefinitionEditorLinks.Edit(reference, path, part ? DefinitionValueTypes.Object : type, pointer),
            ["jsonUrl"] = reason is null ? DefinitionEditorLinks.Json(reference, path, pointer) : "", ["readOnly"] = reason ?? ""
        };
    }
}

/// <summary>The operations an action can run: <c>ref</c> (Model.Action), <c>permission</c>, <c>arguments</c> (the names the operation takes) and <c>args</c>,
/// the same with the source each name suggests, as an action writes them.</summary>
public sealed class OperationCatalogGridProvider(OperationCatalog catalog) : DefinitionHandler("operation-catalog"), IGridDataProvider
{
    public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var rows = catalog.Describe().Select(o => new Dictionary<string, object?>
            {
                ["ref"] = o.Model + "." + o.Action, ["permission"] = o.Permission ?? "", ["arguments"] = string.Join(", ", o.Arguments),
                ["args"] = "{ " + string.Join(", ", o.Arguments.Select(a => $"\"{a}\": \"{Suggest(a)}\"")) + " }",
            });
        return Task.FromResult(GridRows.Answer(rows, request.Grid));
    }

    public static string Suggest(string argument) => argument switch
    {
        "actor" or "userName" or "performedBy" => "context:userName",
        "roles" => "context:roles",
        "employeeId" => "context:employeeId",
        "culture" => "context:culture",
        _ => "field:" + argument,
    };
}

/// <summary>The definitions of the kind the query names (<c>kind</c>) as choices, the ones a model gives without being written included: the key, shown with
/// its title. Without a kind there is nothing to choose.</summary>
public sealed class DefinitionKeyOptionsProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-keys"), IDataSourceProvider
{
    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (request.Query?.GetValueOrDefault("kind") is not { Length: > 0 } kind) return [];
        using var scope = scopes.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IDefinitionStore>();
        var written = (await store.ListPublishedAsync(kind, ct: ct)).Select(d => (d.Key, d.TitleJson));
        var ofModels = (await store.ListPublishedAsync("model", ct: ct))
            .SelectMany(m => DerivedModelStore.DerivedKeys(m.Key).Where(d => d.Kind == kind).Select(d => (d.Key, m.TitleJson)));
        var culture = CultureInfo.GetCultureInfo(request.Culture);
        return written.Concat(ofModels).DistinctBy(d => d.Key).OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => new FieldOption
        {
            Value = d.Key,
            Label = TranslatableText.Literal(PageRenderer.TitleOf(d.TitleJson, culture) is { Length: > 0 } title ? $"{title} ({d.Key})" : d.Key)
        }).ToList();
    }
}

/// <summary>Who may design and who may publish: one row per role with <c>role</c>, <c>view</c>, <c>create</c>, <c>edit</c>, <c>approve</c> (yes or no, from the
/// permission matrix through the same access check the pages use) and <c>separation</c>, in the language of the reader.</summary>
public sealed class DefinitionSodGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-sod"), IGridDataProvider
{
    /// <summary>The separation note of a role from what it may do; null when it may do neither. Pure.</summary>
    public static TranslatableText? Separation(bool edit, bool approve)
        => edit || approve ? EngineText(edit && approve ? "duties.designAndPublish" : edit ? "duties.designOnly" : "duties.publishOnly") : null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var access = scope.ServiceProvider.GetRequiredService<IDefinitionAccess>();
        var roles = await db.Roles.AsNoTracking().Select(r => r.Name!).OrderBy(n => n).ToListAsync(ct);
        var rows = new List<Dictionary<string, object?>>();
        string YesNo(bool b) => DefaultTexts.In(EngineText(b ? "engine.yes" : "engine.no"), request.Culture);
        foreach (var role in roles)
        {
            async Task<bool> Can(string action) => await access.CanOpenAsync("Definitions." + action, [role], ct);
            bool view = await Can("View"), create = await Can("Create"), edit = await Can("Edit"), approve = await Can("Approve");
            if (!view && !create && !edit && !approve) continue;
            rows.Add(new Dictionary<string, object?> { ["role"] = role, ["view"] = YesNo(view), ["create"] = YesNo(create), ["edit"] = YesNo(edit),
                ["approve"] = YesNo(approve), ["separation"] = Separation(edit, approve) is { } note ? DefaultTexts.In(note, request.Culture) : "" });
        }
        return GridRows.Answer(rows, request.Grid);
    }
}
