using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// <c>record-attachments</c>: the files of one record of a model with <c>attachments</c>. Parameters: <c>recordType</c> (the model, <c>m.x</c>). The record is
/// the grid filter <c>id</c> (<c>/d/{key}?f.id=12</c>); without one there are no rows. The model's read right is the gate; a record the user may not see (row
/// access) or that does not exist has no files.
/// Rows: <c>attachmentId</c>, <c>fileName</c>, <c>fileSize</c>, <c>uploadDate</c>, oldest first; the download is <c>/Files/Download/{attachmentId}</c>.
/// </summary>
public sealed class RecordAttachmentsProvider(IServiceScopeFactory scopes) : DefinitionHandler(ProviderKey), IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const string ProviderKey = "record-attachments";

    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        foreach (var (name, _) in parameters ?? [])
            if (name != "recordType") errors.Unknown("/" + name, $"'{name}' is not a setting of {ProviderKey}; it takes recordType.");
        if (!RecordSql.IsModelKey(Str(parameters?["recordType"]), out _, out _))
            errors.Required("/recordType", "recordType is the address of the model (m.x) whose attachments are listed.");
    }

    /// <summary>The record id of the grid filter <c>id</c>; null when none is given.</summary>
    public static int? RecordId(PEMS.Application.Grids.GridRequest grid)
        => grid.Filters.FirstOrDefault(f => string.Equals(f.Field, "id", StringComparison.OrdinalIgnoreCase)) is { } filter
           && int.TryParse(FormEngine.NormalizeDigits(filter.Value.Trim()), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var (type, may) = await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct);   // the gate MayAsync asks
        if (type is not { IsModel: true }) throw new PEMS.Application.Grids.GridQueryException("unknown model");
        if (!may) throw new UnauthorizedAccessException();
        var spec = await ModelAttachments.SpecAsync(services, type.Key, ct)
            ?? throw new PEMS.Application.Grids.GridQueryException("the model declares no attachments");
        if (RecordId(request.Grid) is not { } id || !await ModelAttachments.MayReadRecordAsync(services, type.Key, id, request.Roles, request.UserName, ct))
            return (Array.Empty<object>(), 0);
        return await ModelAttachments.FilesAsync(services.GetRequiredService<PEMSDbContext>(), spec, id, request.Grid.Page, request.Grid.PageSize, ct);
    }
}

/// <summary>
/// <c>record.attach</c>: one posted file added to a record of a model with <c>attachments</c>. Parameters: <c>recordType</c> (the model, <c>m.x</c>), <c>id</c>
/// (the posted value with the record id, default <c>id</c>), <c>file</c> (the form field of the file, default <c>file</c>), <c>nameField</c> (optional: a
/// posted text with the name to store, extension included). In the old order: a file is chosen, it fits the model's limit, the upload guard accepts it for the
/// model's profile; then the record must exist and be readable by the user (the model's read right and row access); then the file is stored in the model's
/// folder by the storage provider and its row written (the link column, the user's employee, local time, the AI status NotApplicable, the plain byte type), as
/// the old upload of a module function wrote it. Returns <c>attachmentId</c>. The definition's own permission and <c>success</c>/<c>redirect</c> say the rest.
/// </summary>
public sealed class RecordAttachAction(IUploadGuard guard, IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler,
    IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.attach";
    private static readonly System.Text.RegularExpressions.Regex FieldName = new("^[A-Za-z][A-Za-z0-9_.-]{0,60}$",
        System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:record.attach");

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        foreach (var (name, _) in parameters ?? [])
            if (!Allowed.Contains(name))
                errors.Unknown("/" + name, $"'{name}' is not a setting of {HandlerKey}; it takes recordType, id, file, nameField, multiple, optional, "
                    + "maxFiles, role, official and hash.");
        foreach (var name in new[] { "multiple", "optional", "official", "hash" })
            errors.Expect(parameters?[name], IsYesNo, "/" + name, $"{name} is true or false.");
        if (parameters?["role"] is { } role && Str(role) is not { Length: > 0 and <= 30 })
            errors.WrongType("/role", "role is a text of 1 to 30 characters: what the file is of the record.");
        errors.ExpectRange(parameters?["maxFiles"], 1, 100, "/maxFiles", "maxFiles is a whole number from 1 to 100.");
        if (!RecordSql.IsModelKey(Str(parameters?["recordType"]), out _, out _))
            errors.Required("/recordType", "recordType is the address of the model (m.x) whose record gets the file.");
        foreach (var name in new[] { "id", "file", "nameField" })
            if (parameters?[name] is { } node && (Str(node) is not { } text || !FieldName.IsMatch(text)))
                errors.Add(new("/" + name, "invalid-field", "Def_Err_Type", $"{name} is the name of a posted form field."));
    }

    /// <summary>The run's first check, asked by the executor too: the model's read right (its row access is asked for the record itself).</summary>
    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
        => RecordAccess.MayReadAsync(scopes, new Dictionary<string, string?> { ["recordType"] = Str(invocation.Parameters?["recordType"]) }, invocation.Roles,
            ct);

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (ValidateParameters(p).Count > 0) return ActionOutcome.NotSetUp;
        if (!await MayAsync(invocation, ct)) return ActionOutcome.NotPermitted;
        var modelKey = Str(p!["recordType"])!;
        var fileField = Str(p["file"]) ?? "file";

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (await ModelAttachments.SpecAsync(services, modelKey, ct) is not { } spec || ModelAttachments.ProfileOf(spec.Profile) is not { } profile)
            return ActionOutcome.NotSetUp;

        // "multiple": true stores every file of the field, "optional": true does nothing without one; all are checked before the first is stored
        var files = (invocation.Files ?? []).Where(f => f.Field == fileField && f.Length > 0).Take(On(p["multiple"]) ? int.MaxValue : 1).ToList();
        if (files.Count == 0) return On(p["optional"]) ? Stored("") : ActionOutcome.Refused(fileField, ModelAttachments.ChooseFile);
        if (p["maxFiles"] is JsonValue limit && limit.TryGetValue<int>(out var most) && files.Count > most)
            return ActionOutcome.Refused(fileField, Msg($"At most {most} files are allowed.", $"حداکثر {most} فایل مجاز است."));
        var names = new List<string>();
        foreach (var file in files)
        {
            if (spec.MaxFileMb is { } limitMb && file.Length > limitMb * 1024L * 1024L)
                return ActionOutcome.Refused(fileField, ModelAttachments.TooLarge(file.FileName, limitMb));
            var check = await guard.CheckAsync(profile, file.FileName, file.ContentType, file.Length, file.Open, ct);
            if (!check.Ok) return ActionOutcome.Refused(fileField, ModelAttachments.Refused(file.FileName, check.Error));
            names.Add(check.FileName ?? file.FileName);
        }

        var posted = invocation.Values.GetValueOrDefault(Str(p["id"]) ?? "id");
        if (RecordLookups.Id(posted is null ? null : FormEngine.NormalizeDigits(posted.Trim())) is not { } id
            || !await ModelAttachments.MayReadRecordAsync(services, modelKey, id, invocation.Roles, invocation.UserName, ct))
            return ActionOutcome.Refused(RefusalTexts.Gone);

        var db = services.GetRequiredService<PEMSDbContext>();
        var by = (await EntityUser.OfAsync(db, invocation.UserName, ct)).EmployeeId;
        var stored = 0;
        foreach (var (file, checkedName) in files.Zip(names))
        {
            var name = ModelAttachments.NameOf(files.Count == 1 && Str(p["nameField"]) is { } nameField ? invocation.Values.GetValueOrDefault(nameField)
                : null, checkedName, file.FileName);
            string key;
            string? hash = null;
            if (On(p["hash"]))
                await using (var content = file.Open()) hash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(content, ct));
            await using (var stream = file.Open()) key = await services.GetRequiredService<IFileStorageService>().SaveAsync(spec.Folder, name, stream);

            var row = ModelAttachments.NewFile();
            (row.FileName, row.FileExtension, row.FilePath, row.FileSize, row.MimeType) = (name, Path.GetExtension(name), key, file.Length,
                "application/octet-stream");
            (row.UploadedById, row.UploadDate, row.IsActive, row.AIStatus) = (by, Clock.Now, true, "NotApplicable");
            (row.FileRole, row.IsOfficial, row.FileHash) = (Str(p["role"]), On(p["official"]), hash);
            ModelAttachments.LinkProperty(spec.Link)!.SetValue(row, (int?)id);
            db.Add(row);
            await db.SaveChangesAsync(ct);
            stored = row.AttachmentId;
        }
        return Stored(stored.ToString(CultureInfo.InvariantCulture));
    }

    private static ActionOutcome Stored(string id) => ActionOutcome.Done(returned: new Dictionary<string, string?> { ["attachmentId"] = id });
}

/// <summary>
/// The decision of <c>/Files/Download</c> and <c>/Files/Preview</c> for a file that a model owns: a file whose link column a published model declares
/// (<c>attachments.link</c>) opens for whoever may read that record (<see cref="ModelAttachments.MayReadRecordAsync"/>); when several models claim it, every
/// one must allow it. A file no link column ties to a record is the file of the records that hold its number (<c>attachments.fields</c>), else a record of its
/// own (<c>attachments.own</c>); a file no published model opens stays closed. Scoped: it reads with the request's services.
/// </summary>
public sealed class ModelAttachmentAccess(IServiceProvider services)
{
    /// <summary>Whether the user may open the file. Closed unless a published model says it is its own and opens it.</summary>
    public async Task<bool> MayOpenAsync(IStoredFile attachment, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        if (await MayReadAsync(attachment, roles, userName, ct) is { } linked) return linked;
        var db = services.GetRequiredService<PEMSDbContext>();
        var holders = (await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct))
            .Select(m => ModelAttachments.HolderOf(m.Key, m.PayloadJson)).OfType<ModelFileHolder>().ToList();
        var files = holders.Where(h => h.Own is not null && ModelAttachments.IsFileModel(db, h.Model)).ToList();
        // the file of a record whose model is not served (its module is switched off, the model is not published)
        if (ModelAttachments.HasRecord(db.Model, attachment, files.SelectMany(h => h.Own!).ToList())) return false;
        var held = false;
        foreach (var holder in holders)
        {
            var (holds, may) = await ModelAttachments.HeldAsync(services, holder, attachment.AttachmentId, roles, userName, ct);
            if (may) return true;
            held |= holds;
        }
        if (held) return false;
        foreach (var holder in files)
            if (await ModelAttachments.MayOpenFileAsync(services, holder.Model, holder.Access, attachment.AttachmentId, roles, userName, ct) == true)
                return true;
        return false;
    }

    /// <summary>The decision by the link columns alone; null when no published model owns the file through one.</summary>
    public async Task<bool?> MayReadAsync(IStoredFile attachment, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var models = await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct);
        bool? decided = null;
        foreach (var (model, id, spec) in ModelAttachments.Owners(attachment, models.Select(m => (m.Key, m.PayloadJson))))
        {
            var may = await ModelAttachments.MayOpenFileAsync(services, model, spec.Access, id, roles, userName, ct);
            if (may == false) return false;
            decided = decided == true || may == true;   // no such record here: the link column serves several models, and one of them must hold it
        }
        return decided;
    }
}
