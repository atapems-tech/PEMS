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
        var search = (request.Grid.Search ?? "").Trim();
        var rows = DefaultTexts.Keys.Select(key => (Key: key, Text: DefaultTexts.Text(key)))
            .Where(t => search.Length == 0 || t.Text.Texts.Values.Append(t.Key).Any(w => w.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(t => t.Key, StringComparer.Ordinal).ToList();
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).Select(t => (object)new Dictionary<string, object?>
        {
            ["key"] = t.Key, ["en"] = DefaultTexts.In(t.Text, "en"), ["fa"] = DefaultTexts.In(t.Text, "fa"), ["changed"] = changed.ContainsKey(t.Key),
        }).ToList(), rows.Count);
    }
}

/// <summary>Missing translations of published definitions: every language map (an object with <c>en</c> or <c>fa</c>) of a published form, page or menu whose
/// other language is empty or absent is one row.</summary>
public sealed class DefinitionTranslationsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-translations"), IGridDataProvider
{
    private static readonly string[] Languages = ["en", "fa"];

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var kind = WorkbenchRows.FilterValue(request, "kind");
        var published = (await WorkbenchRows.SectionsAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), ct))
            .OfKinds(kind == "" ? ["form", "page", "menu"] : [kind]);
        var rows = new List<object>();
        foreach (var d in published)
        {
            try
            {
                using var doc = JsonDocument.Parse(d.PayloadJson);
                Walk(doc.RootElement, "", (path, missing, shown) => rows.Add(new Dictionary<string, object?>
                    { ["ref"] = $"{d.AppKey}:{d.Kind}:{d.Key}", ["kind"] = d.Kind, ["key"] = d.Key, ["path"] = path, ["missing"] = missing,
                        ["shown"] = shown }));
            }
            catch (JsonException) { }
        }
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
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
            at => DefinitionParts.ShortOf(served.Summary.Kind, root, at, served.Held is null) is not null, ReadOnlyPlaces.Of(served, version));
        // the sections of a definition come in the catalog's order, whatever order the row keeps them in (a name the catalog does not know comes last)
        if (JsonPointer.Segments(pointer).Count == 0 && served.Held is null
            && DefinitionCatalog.Sections.TryGetValue(served.Summary.Kind, out var order))
        {
            var places = order.Select((name, at) => (name, at)).ToDictionary(p => p.name, p => p.at, StringComparer.Ordinal);
            rows = rows.OrderBy(r => places.GetValueOrDefault((string)((Dictionary<string, object?>)r)["index"]!, int.MaxValue)).ToList();
        }
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    /// <summary>The rows of the node at <paramref name="pointer"/>: one per item of a list or property of an object; nothing for a single value. In a list
    /// <paramref name="shortens"/> tells, a plain text is a part written short (a column by its field alone), so it is edited as one.</summary>
    public static List<object> Rows(string reference, string pointer, JsonNode? node, IReadOnlyList<DefinitionFieldError> problems,
        Func<string, bool>? shortens = null, ReadOnlyPlaces? places = null)
    {
        var rows = new List<object>();
        if (node is JsonArray array)
            for (var i = 0; i < array.Count; i++) rows.Add(Row(i.ToString(), array[i], reference, pointer, problems, shortens, places));
        else if (node is JsonObject obj)
            foreach (var p in obj) rows.Add(Row(p.Key, p.Value, reference, pointer, problems, shortens, places));
        return rows;
    }

    private static object Row(string index, JsonNode? item, string reference, string pointer, IReadOnlyList<DefinitionFieldError> problems,
        Func<string, bool>? shortens, ReadOnlyPlaces? places)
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
            ["problem"] = problem is null ? "" : (problem.Pointer == path ? problem.Message : $"{problem.Pointer}: {problem.Message}"),
            ["openUrl"] = type is DefinitionValueTypes.Object or DefinitionValueTypes.List ? DefinitionEditorLinks.Open(reference, path) : "",
            ["editUrl"] = reason is not null || part && type == DefinitionValueTypes.List ? ""
                : DefinitionEditorLinks.Edit(reference, path, part ? DefinitionValueTypes.Object : type, pointer),
            ["jsonUrl"] = reason is null ? DefinitionEditorLinks.Json(reference, path, pointer) : "", ["readOnly"] = reason ?? ""
        };
    }
}

/// <summary>The operations of the product as rows for the action designer picker: <c>ref</c> (Model.Action), <c>model</c>, <c>action</c>, <c>permission</c>,
/// <c>arguments</c> (the names the operation takes).</summary>
public sealed class OperationCatalogGridProvider(OperationCatalog catalog) : DefinitionHandler("operation-catalog"), IGridDataProvider
{
    public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var search = (request.Grid.Search ?? "").Trim();
        var all = catalog.Describe().Where(o => search.Length == 0 || o.Model.Contains(search, StringComparison.OrdinalIgnoreCase)
            || o.Action.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        var page = Math.Max(1, request.Grid.Page);
        IReadOnlyList<object> rows = all.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize)
            .Select(o => (object)new Dictionary<string, object?> { ["ref"] = o.Model + "." + o.Action, ["model"] = o.Model, ["action"] = o.Action,
                ["permission"] = o.Permission ?? "", ["arguments"] = string.Join(", ", o.Arguments) }).ToList();
        return Task.FromResult((rows, all.Count));
    }
}

/// <summary>The arguments of one operation as rows for the action designer: filter <c>ref</c> = <c>Model.Action</c>.</summary>
public sealed class OperationArgumentsGridProvider(OperationCatalog catalog) : DefinitionHandler("operation-arguments"), IGridDataProvider
{
    public static string Suggest(string argument) => argument switch
    {
        "actor" or "userName" or "performedBy" => "context:userName",
        "roles" => "context:roles",
        "employeeId" => "context:employeeId",
        "culture" => "context:culture",
        _ => "field:" + argument,
    };

    public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        var dot = reference.IndexOf('.');
        var operation = dot <= 0 ? null : catalog.Describe().FirstOrDefault(o => o.Model == reference[..dot] && o.Action == reference[(dot + 1)..]);
        if (operation is null) return Task.FromResult(((IReadOnlyList<object>)[], 0));
        var json = "{ " + string.Join(", ", operation.Arguments.Select(a => $"\"{a}\": \"{Suggest(a)}\"")) + " }";
        IReadOnlyList<object> rows = operation.Arguments.Select(a => (object)new Dictionary<string, object?> { ["argument"] = a, ["source"] = Suggest(a),
            ["json"] = json }).ToList();
        return Task.FromResult((rows, rows.Count));
    }
}

/// <summary>Who may design and who may publish: one row per role with <c>role</c>, <c>view</c>, <c>create</c>, <c>edit</c>, <c>approve</c> (yes or no, from the
/// permission matrix through the same access check the pages use) and <c>separation</c>.</summary>
public sealed class DefinitionSodGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-sod"), IGridDataProvider
{
    /// <summary>The separation note of a role from what it may do. Pure.</summary>
    public static string Separation(bool edit, bool approve) => edit && approve ? "one person can design and publish" : edit ? "designs only" : approve
        ? "publishes only" : "";

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var access = scope.ServiceProvider.GetRequiredService<IDefinitionAccess>();
        var roles = await db.Roles.AsNoTracking().Select(r => r.Name!).OrderBy(n => n).ToListAsync(ct);
        var rows = new List<object>();
        foreach (var role in roles)
        {
            async Task<bool> Can(string action) => await access.CanOpenAsync("Definitions." + action, [role], ct);
            bool view = await Can("View"), create = await Can("Create"), edit = await Can("Edit"), approve = await Can("Approve");
            if (!view && !create && !edit && !approve) continue;
            string YesNo(bool b) => b ? "yes" : "no";
            rows.Add(new Dictionary<string, object?> { ["role"] = role, ["view"] = YesNo(view), ["create"] = YesNo(create), ["edit"] = YesNo(edit),
                ["approve"] = YesNo(approve), ["separation"] = Separation(edit, approve) });
        }
        return (rows, rows.Count);
    }
}
