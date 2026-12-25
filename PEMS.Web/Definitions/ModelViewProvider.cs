using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1294 (IB1b): <c>model-view</c>, the rows of a screen's view (ScreenViews.Source): <c>{ "kind": "grid", "provider": "model-view", "parameters": { "recordType": "m.x", "view": "board",
/// "group": "status", "paths": ["assigned-team.name"], "flags": { "overdue": "is-overdue", "conflict": { "overlap": "assigned-employee", "start": "planned-start", "end": "planned-finish",
/// "except": { "status": ["cancelled", "rejected"] } } }, "window": { "from": "-90d", "to": "+365d" } } }</c>. The rows are those of the model's grid source <c>m.x</c> (the same columns, label
/// columns, row access and hidden fields, read by the record grid provider), each with <c>version</c> (its row version), <c>allowed</c> on a board of the workflow's status (the statuses the card
/// may be dropped on, <see cref="ModelViews.Allowed"/>) and <c>flags</c> when the view names flags.
/// </summary>
public sealed class ModelViewProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    /// <summary>SCRUM-1283: the read of the model, as the record grid it reads through checks it.</summary>
    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public string Key => ScreenViews.Provider;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static readonly string[] FieldNames = ["date", "end", "lane", "group", "parent", "title", "subtitle", "badge", "image"];

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]), out _, out _))
            errors.Add(new("/recordType", "required", "Def_Err_Required", "parameters.recordType is the address of a model (module.model) whose rows the view shows."));
        if (EntityJson.Str(parameters?["view"]) == "attachments")   // SCRUM-1294 IB5
        {
            if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["model"]), out _, out _))
                errors.Add(new("/model", "required", "Def_Err_Required", "parameters.model is the address of the file model (module.model)."));
            foreach (var name in new[] { "owner", "file" })
                if (parameters?[name] is { } fileNode && !Slug.IsValid(EntityJson.Str(fileNode)))
                    errors.Add(new("/" + name, "invalid-name", "Def_Err_Key", $"parameters.{name} is a field slug of the file model."));
            if (!Slug.IsValid(EntityJson.Str(parameters?["owner"]))) errors.Add(new("/owner", "required", "Def_Err_Required", "parameters.owner is the reference field of the file model that names the record."));
        }
        if (EntityJson.Str(parameters?["view"]) is not { } view || !ScreenFields.ViewKinds.ContainsKey(view))
            errors.Add(new("/view", "required", "Def_Err_Required", "parameters.view is one of " + string.Join(", ", ScreenFields.ViewKinds.Keys) + "."));
        foreach (var name in FieldNames)
            if (parameters?[name] is { } node && !ScreenFields.IsPath(EntityJson.Str(node)))
                errors.Add(new("/" + name, "invalid-name", "Def_Err_Key", $"parameters.{name} is a field slug."));
        if (parameters?["paths"] is { } paths && (paths is not JsonArray list || list.Any(p => !ScreenFields.IsPath(EntityJson.Str(p)))))
            errors.Add(new("/paths", "wrong-type", "Def_Err_Type", "parameters.paths is a list of field paths (assigned-team.name)."));
        if (parameters?["flags"] is { } flags)
        {
            if (flags is not JsonObject flagSet) errors.Add(new("/flags", "wrong-type", "Def_Err_Type", "parameters.flags is { overdue, conflict }."));
            else
            {
                if (flagSet["overdue"] is { } overdue && !Slug.IsValid(EntityJson.Str(overdue)))
                    errors.Add(new("/flags/overdue", "invalid-name", "Def_Err_Key", "flags.overdue is the slug of the field that says a row is overdue."));
                if (flagSet["conflict"] is { } conflict && ConflictRule.Parse(conflict as JsonObject) is null)
                    errors.Add(new("/flags/conflict", "wrong-type", "Def_Err_Type", "flags.conflict is { overlap, start, end, except }."));
            }
        }
        if (parameters?["window"] is { } window
            && (window is not JsonObject w || ViewWindow.Parse(EntityJson.Str(w["from"]), EntityJson.Str(w["to"]), DateTime.Today) is null))
            errors.Add(new("/window", "wrong-type", "Def_Err_Type", "parameters.window is { from, to }: days from today (-90d, +365d) or dates (2026-01-01), from before to."));
        return errors;
    }

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (gated, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);   // SCRUM-1283: the gate MayAsync asks
        var type = gated is { IsModel: true } ? gated : throw new GridQueryException("unknown model");
        if (!may) throw new UnauthorizedAccessException();
        if (request.Parameters.GetValueOrDefault("view") == "attachments") return await AttachmentsAsync(services, type, request, ct);   // SCRUM-1294 IB5
        if (request.Parameters.GetValueOrDefault("view") == "preview") return await PreviewAsync(services, type, request, ct);   // SCRUM-1294 IB6b
        // the rows of the model's own grid source, read by the record grid (its row access, hidden fields and lookups), with the paths the view shows
        var parameters = await ModelViews.GridOfAsync(services, type, request.Parameters.GetValueOrDefault("paths"), ct);
        var (items, total) = await new RecordGridProvider(scopes).QueryAsync(new GridDataRequest(request.Grid, request.Culture, request.Roles, request.UserName, parameters), ct);
        var rows = items.OfType<Dictionary<string, object?>>().ToList();
        if (rows.Count == 0) return (items, total);

        var db = services.GetRequiredService<PEMSDbContext>();
        var versions = await ModelViews.VersionsAsync(db, type, rows.Select(r => RecordLookups.Id(r.GetValueOrDefault("id"))).OfType<int>().ToList(), ct);
        foreach (var row in rows) row["version"] = RecordLookups.Id(row.GetValueOrDefault("id")) is { } rowId ? versions.GetValueOrDefault(rowId) : null;

        // a board of the workflow's status: the statuses each card may be dropped on, each transition gated once
        if (request.Parameters.GetValueOrDefault("view") == "board" && ModelFlow.StatusField(type) is { } statusField
            && request.Parameters.GetValueOrDefault("group") == statusField.Name && await ModelFlows.ForAsync(services, type, ct) is { } flow)
        {
            var gate = await ModelViews.GateAsync(services, type, flow, request.Roles, ct);
            var allowed = ModelViews.Allowed(flow, statusField, gate, rows, request.UserName, request.Roles);
            for (var i = 0; i < rows.Count; i++) rows[i]["allowed"] = allowed[i];
        }
        var flags = ModelViews.Flags(rows, JsonNode.Parse(request.Parameters.GetValueOrDefault("flags") ?? "null") as JsonObject,
            JsonNode.Parse(request.Parameters.GetValueOrDefault("window") ?? "null") as JsonObject, DateTime.Today);
        if (flags is not null)
            for (var i = 0; i < rows.Count; i++) rows[i]["flags"] = flags[i];
        return (rows.Cast<object>().ToList(), total);
    }

    /// <summary>
    /// SCRUM-1294 (IB5): the files of the record <c>f.id</c> of the screen's model: the record must be one the user sees, the file model is read through its own read gate and grid (row
    /// access, hidden fields), filtered on its reference <c>owner</c> (<c>m.x/id</c>), newest first with the <c>/a/</c> address of each file (<see cref="ScreenViews.Attachments"/>).
    /// </summary>
    private async Task<(IReadOnlyList<object> Items, int Total)> AttachmentsAsync(IServiceProvider services, RecordType type, GridDataRequest request, CancellationToken ct)
    {
        if (await ModelViews.OwnerIdAsync(services, type, request.Grid, request.Roles, request.UserName, ct) is not { } id) return ([], 0);
        var (fileType, files) = await ModelViews.OwnedRowsAsync(scopes, services, request.Parameters.GetValueOrDefault("model"), request.Parameters.GetValueOrDefault("owner")!,
            ScreenViews.OwnerOf(type.Key, id), request.Culture, request.Roles, request.UserName, ct);
        var rows = ScreenViews.Attachments(files, fileType.Key, request.Parameters.GetValueOrDefault("name"), request.Parameters.GetValueOrDefault("file"));
        return (rows.Cast<object>().ToList(), rows.Count);
    }

    /// <summary>
    /// SCRUM-1294 (IB6b): the preview of the record <c>f.id</c>: <c>f.part=file</c> gives the previewed file as one row <c>{ id, src, title }</c> (its <c>/a/</c> address), <c>f.part=pins</c> the
    /// pins of the record (or, with <c>pins.file</c>, of the previewed file). The record must be one the user sees; the file and pin models are read through their own gates and grids.
    /// </summary>
    private async Task<(IReadOnlyList<object> Items, int Total)> PreviewAsync(IServiceProvider services, RecordType type, GridDataRequest request, CancellationToken ct)
    {
        if (await ModelViews.OwnerIdAsync(services, type, request.Grid, request.Roles, request.UserName, ct) is not { } id
            || JsonNode.Parse(request.Parameters.GetValueOrDefault("file") ?? "null") is not JsonObject file) return ([], 0);
        var ownerValue = id.ToString(CultureInfo.InvariantCulture);
        var (fileType, fileRows) = await ModelViews.OwnedRowsAsync(scopes, services, EntityJson.Str(file["model"]), EntityJson.Str(file["owner"]) ?? "", ownerValue, request.Culture, request.Roles, request.UserName, ct);
        var previewed = ScreenViews.PreviewedFile(file, fileRows);
        if (request.Grid.Filters.FirstOrDefault(f => f.Field == "part")?.Value == "pins")
        {
            if (JsonNode.Parse(request.Parameters.GetValueOrDefault("pins") ?? "null") is not JsonObject pins) return ([], 0);
            var (_, pinRows) = await ModelViews.OwnedRowsAsync(scopes, services, EntityJson.Str(pins["model"]), EntityJson.Str(pins["owner"]) ?? "", ownerValue, request.Culture, request.Roles, request.UserName, ct);
            var shown = ScreenViews.Pins(pins, pinRows, previewed?.GetValueOrDefault("id"));
            return (shown.Cast<object>().ToList(), shown.Count);
        }
        if (previewed is null) return ([], 0);
        var db = services.GetRequiredService<PEMSDbContext>();
        var (srcType, srcRow) = (fileType, (IReadOnlyDictionary<string, object?>?)previewed);
        if (EntityJson.Str(file["src"]) is { } src)   // the row is not the file itself (a submission and its attachment): the file is the row its lookup names
        {
            srcRow = null;
            if (fileType.Field(src)?.Target is { } target && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(target, ct) is { } targetType
                && RecordLookups.Id(previewed.GetValueOrDefault(src)) is { } targetId && await RecordRowAccess.CanSeeAsync(db, targetType, targetId, request.Roles, request.UserName, ct))
                (srcType, srcRow) = (targetType, await RecordFields.RowAsync(db, targetType, targetId, ct));
        }
        if (srcRow is null || ModelViews.StoredFile(srcType, srcRow) is not { } key) return ([], 0);
        var (module, model) = srcType.Key.Split('.') is [var m, var x] ? (m, x) : (srcType.Key, "");
        var row = new Dictionary<string, object?>
        {
            ["id"] = previewed.GetValueOrDefault("id"),
            ["src"] = RecordFiles.PreviewSrc(module, model, key, Convert.ToString(srcRow.GetValueOrDefault("id"), CultureInfo.InvariantCulture)),
            ["title"] = Path.GetFileName(key),
        };
        return ([row], 1);
    }
}
