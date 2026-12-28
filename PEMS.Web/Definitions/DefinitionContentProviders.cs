using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// What the definitions hold: their texts, their payload, the operations they call, the menu and the duties kept apart.

/// <summary>
/// The texts the engines write themselves (<see cref="DefaultTexts"/>), one row each: <c>key</c>, <c>en</c> and <c>fa</c> as they are shown now, and
/// <c>changed</c>. They are changed in the settings of a module (<c>settings.texts</c>). The search looks at all three.
/// </summary>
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

/// <summary>
/// Missing translations of published definitions: every language map (an object with <c>en</c> or <c>fa</c>) of a published form, page or menu whose other
/// language is empty or absent is one row: <c>ref</c>, <c>kind</c>, <c>key</c>, <c>path</c> in the payload, <c>missing</c> (the language), <c>shown</c> (the
/// text a user sees through the fallback). Filter <c>kind</c> narrows to one kind.
/// </summary>
public sealed class DefinitionTranslationsGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("definition-translations"), IGridDataProvider
{
    private static readonly string[] Languages = ["en", "fa"];

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var kind = WorkbenchRows.FilterValue(request, "kind");
        // the definitions as they are served, the ones the stored containers give included (their own rows are archived), by their old kind and key
        var published = await PEMS.Persistence.Services.DefinitionStore.PublishedOfKindsAsync(db,
            await WorkbenchRows.SectionsAsync(scope.ServiceProvider, db, ct), kind == "" ? new[] { "form", "page", "menu" } : new[] { kind }, ct);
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

/// <summary>
/// The parts of one definition as rows for the designers and the generic editor: filter <c>ref</c> (appKey:kind:key) and <c>pointer</c> (a JSON Pointer to a
/// list or an object, default /fields). The open draft is read when there is one, otherwise the published version. A list gives one row per item, an object one
/// row per property (<c>index</c> is the property name).
/// Columns: <c>rowId</c>, <c>index</c>, <c>summary</c>, <c>json</c>, and for the editor <c>path</c> (the pointer of the row), <c>type</c>
/// (<see cref="DefinitionValueTypes"/>), <c>en</c> and <c>fa</c> (the two languages of a text, side by side), <c>problem</c> (the first finding of the kind's
/// validator at or under the row), <c>openUrl</c> (an object or a list) and <c>editUrl</c> (the form for its type).
/// </summary>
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
        var problems = await DefinitionEditorProblems.OfAsync(scope.ServiceProvider, served.Summary, document, ct);
        var rows = Rows(reference, pointer, JsonPointer.Resolve(root, pointer), problems,
            at => DefinitionParts.ShortOf(served.Summary.Kind, root, at) is not null, ReadOnlyPlaces.Of(served, version));
        // the sections of a stored container come in the catalog's order, whatever order the row keeps them in (a name the catalog does not know comes last)
        if (JsonPointer.Segments(pointer).Count == 0 && root is JsonObject sections
            && DefinitionCatalog.Sections.TryGetValue(served.Summary.Kind, out var order)
            && DefinitionSections.IsSectioned(served.Summary.Kind, sections))
        {
            var places = order.Select((name, at) => (name, at)).ToDictionary(p => p.name, p => p.at, StringComparer.Ordinal);
            rows = rows.OrderBy(r => places.GetValueOrDefault((string)((Dictionary<string, object?>)r)["index"]!, int.MaxValue)).ToList();
        }
        var page = Math.Max(1, request.Grid.Page);
        return (rows.Skip((page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    /// <summary>
    /// The rows of the node at <paramref name="pointer"/>: one per item of a list or property of an object; nothing for a single value. In a list
    /// <paramref name="shortens"/> tells, a plain text is a part written short (a column by its field alone), so it is edited as one. A read-only part
    /// (<paramref name="places"/>) has the reason in <c>readOnly</c> and is only opened.
    /// </summary>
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

/// <summary>
/// The arguments of one operation as rows for the action designer: filter <c>ref</c> = <c>Model.Action</c>; one row per argument with <c>argument</c>,
/// <c>source</c> (the source the designer suggests: <c>context:userName</c> for <c>actor</c> and <c>userName</c>, <c>context:roles</c> for <c>roles</c>, else
/// <c>field:name</c> of the same name) and the <c>json</c> of the whole arguments object, so an action is written without guessing a name.
/// </summary>
public sealed class OperationArgumentsGridProvider(OperationCatalog catalog) : DefinitionHandler("operation-arguments"), IGridDataProvider
{
    /// <summary>The source a designer suggests for an argument by its name.</summary>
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

/// <summary>
/// The items of a menu definition as an indented tree: filter <c>ref</c> = <c>appKey:menu:key</c> (the published version, or the draft with <c>draft</c> =
/// <c>1</c>); rows <c>id</c> (<c>ref|/items|index</c>, the row id of the designer move buttons), <c>key</c>, <c>title</c> (indented by depth), <c>parent</c>,
/// <c>order</c>, <c>target</c>.
/// </summary>
public sealed class MenuTreeGridProvider(IServiceScopeFactory scopes) : DefinitionHandler("menu-tree"), IGridDataProvider
{
    /// <summary>The items in tree order (children after their parent, siblings by order then key) with their depth; an item whose parent does not exist is
    /// shown at the top level. Pure.</summary>
    public static IReadOnlyList<(int Index, JsonElement Item, int Depth)> Walk(JsonElement items)
    {
        var list = items.EnumerateArray().Select((e, i) => (Index: i, Item: e)).ToList();
        string? KeyOf(JsonElement e) => e.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
        string? ParentOf(JsonElement e) => e.TryGetProperty("parent", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        int OrderOf(JsonElement e) => e.TryGetProperty("order", out var o) && o.TryGetInt32(out var n) ? n : 0;
        var keys = list.Select(x => KeyOf(x.Item)).Where(k => k != null).ToHashSet(StringComparer.Ordinal);
        var result = new List<(int, JsonElement, int)>();
        var seen = new HashSet<int>();
        void Add(string? parent, int depth)
        {
            foreach (var x in list.Where(x => (parent is null ? ParentOf(x.Item) is null || !keys.Contains(ParentOf(x.Item)!) : ParentOf(x.Item) == parent))
                .OrderBy(x => OrderOf(x.Item)).ThenBy(x => KeyOf(x.Item), StringComparer.Ordinal))
            {
                if (!seen.Add(x.Index) || depth > 8) continue;
                result.Add((x.Index, x.Item, depth));
                if (KeyOf(x.Item) is { } k) Add(k, depth + 1);
            }
        }
        Add(null, 0);
        return result;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var reference = WorkbenchRows.FilterValue(request, "ref");
        if (reference.Length == 0) return ([], 0);
        using var scope = scopes.CreateScope();
        var definitions = scope.ServiceProvider.GetRequiredService<IDefinitionService>();
        var id = await HistoryRows.FindAsync(definitions, reference, ct);
        if (id is null) return ([], 0);
        var payload = WorkbenchRows.FilterValue(request, "draft") == "1" ? await definitions.GetDraftAsync(id.Value, ct) : null;
        if (payload is null || !payload.Success)
        {
            var detail = await definitions.GetAsync(id.Value, ct);
            if (!detail.Success || detail.Value!.Summary.PublishedVersion is not { } published) return ([], 0);
            payload = await definitions.GetVersionAsync(id.Value, published, ct);
            if (!payload.Success) return ([], 0);
        }
        using var doc = JsonDocument.Parse(payload.Value!.PayloadJson);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return ([], 0);
        string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var rows = Walk(items).Select(w =>
        {
            var title = w.Item.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.Object
                ? (t.TryGetProperty(request.Culture, out var tl) && tl.ValueKind == JsonValueKind.String ? tl.GetString() : t.TryGetProperty("en", out var te)
                ? te.GetString() : "") : Text(w.Item, "titleKey");
            var target = Text(w.Item, "page") is { Length: > 0 } pg ? "/p/" + pg : Text(w.Item, "form") is { Length: > 0 } fm ? "/f/" + fm
                : Text(w.Item, "url");
            return (object)new Dictionary<string, object?>
            {
                ["id"] = reference + "|/items|" + w.Index, ["key"] = Text(w.Item, "key"), ["title"] = new string('\u00A0', w.Depth * 4) + title,
                    ["parent"] = Text(w.Item, "parent"),
                ["order"] = w.Item.TryGetProperty("order", out var o) && o.TryGetInt32(out var n) ? n : 0, ["target"] = target, ["depth"] = w.Depth,
            };
        }).ToList();
        return (rows, rows.Count);
    }
}

/// <summary>
/// Who may design and who may publish: one row per role with <c>role</c>, <c>view</c>, <c>create</c>, <c>edit</c>, <c>approve</c> (yes or no, from the
/// permission matrix through the same access check the pages use) and <c>separation</c>: <c>one person can design and publish</c> when the role holds both Edit
/// and Approve (the two-person rule, is what stops the author publishing a protected definition), <c>designs only</c>, <c>publishes only</c> or empty.
/// </summary>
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
