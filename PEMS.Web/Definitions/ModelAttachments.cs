using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (E7 of the re-audit): the files of a record are a part of its model. The platform keeps every business file in one table (the class flagged IStoredFile, SCRUM-1382), with one nullable
// key column per owning table (DocumentId, LetterId, TechnicalQueryId, ...). A model names the column that holds its record's id and the storage folder:
//   "attachments": { "link": "TechnicalQueryId", "folder": "tq", "profile": "attachment", "maxFileMb": 20 }
// (sectioned: storage.attachments). Three engine parts read it, none knows a module:
//   - the grid provider record-attachments lists the active files of one record (?f.id=), for whoever may read that record (the model's read right, then its row access);
//   - the handler record.attach stores one posted file through the upload guard (the model's profile and limit) and the storage provider (the model's folder), and writes its row;
//   - ModelAttachmentAccess answers /Files/Download and /Files/Preview for a file whose link column a model declares: the same read right and row access, else 403.
// SCRUM-1415: "access" opens the files by a rule of their own, in the words of rowAccess, where they are not read by whoever reads the record:
//   "access": { "rules": [ { "permission": "Shop.ViewAllBranches" }, { "everyone": true, "where": { "branch": "$userDisciplines" } } ] }
// SCRUM-1417: two more ways a model says which files are its own, and with them every file of the platform is closed unless a model opens it:
//   "attachments": { "fields": [ "attachment", "reply-attachment" ] }   the fields of its records that hold the number of a file (a comment and its reply): it opens for whoever may read the record
//   "attachments": { "own": [ "IntakeProjectId" ] }   the model of the file table itself: a file no record holds is a record of its own; the listed link columns are facts of the file, not its owner
// The texts of a refusal are the old upload path's (operation.invoke with upload), word for word.

/// <summary>The <c>attachments</c> of a model: the link column of the file table that holds the record's id, the storage folder, the upload profile, its own size limit (null: the setting's) and
/// the rule that opens a file (<c>access</c>, null: whoever may read the record).</summary>
public sealed record ModelAttachmentSpec(string Link, string Folder, string Profile, int? MaxFileMb, JsonObject? Access = null);

/// <summary>
/// SCRUM-1417: the files a model has without a link column: the <see cref="Fields"/> of its records that hold the number of a file, or (<see cref="Own"/>, null when it is not that model) the model
/// of the file table, with the link columns that are facts of a file and not its owner. <see cref="Access"/> as in <see cref="ModelAttachmentSpec"/>.
/// </summary>
public sealed record ModelFileHolder(string Model, IReadOnlyList<string> Fields, IReadOnlyList<string>? Own, JsonObject? Access);

public static class ModelAttachments
{
    /// <summary>The model property (flat) and the property of the <c>storage</c> section (sectioned).</summary>
    public const string Property = "attachments";

    /// <summary>SCRUM-1415: the property with the rule that opens a file.</summary>
    public const string AccessProperty = "access";

    /// <summary>SCRUM-1417: the fields that hold the number of a file, and the mark of the model of the file table (<see cref="ModelFileHolder"/>).</summary>
    public const string FieldsProperty = "fields", OwnProperty = "own";

    /// <summary>The profile when the model names none.</summary>
    public const string DefaultProfile = "attachment";

    /// <summary>The largest <c>maxFileMb</c> a model may set (the limit of <c>file.upload</c>).</summary>
    public const int MaxFileMb = 500;

    private static readonly System.Text.RegularExpressions.Regex FolderName = new("^[a-z0-9][a-z0-9/_-]{0,60}$", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("model.attachments");

    /// <summary>SCRUM-1382: the class of the file table: the one that says it is one (<see cref="IStoredFile"/>).</summary>
    private static readonly Type FileType = typeof(IStoredFile).Assembly.GetTypes().Single(t => t is { IsClass: true, IsAbstract: false } && typeof(IStoredFile).IsAssignableFrom(t));

    // the columns of the file table that are not the key of an owning record
    private static readonly HashSet<string> NotLinks = new(StringComparer.Ordinal) { nameof(IStoredFile.AttachmentId), nameof(IStoredFile.UploadedById) };

    /// <summary>A new, empty row of the file table.</summary>
    public static IStoredFile NewFile() => (IStoredFile)Activator.CreateInstance(FileType)!;

    /// <summary>The nullable whole-number property of the file table named <paramref name="link"/> that may hold an owning record's id; null when there is none.</summary>
    public static PropertyInfo? LinkProperty(string? link)
        => link is null || NotLinks.Contains(link) ? null
            : FileType.GetProperty(link, BindingFlags.Public | BindingFlags.Instance) is { PropertyType: var t, CanRead: true, CanWrite: true } p && t == typeof(int?) ? p : null;

    /// <summary>The spec of a valid <c>attachments</c> node; null when the model has none (or it is not valid: the start check refuses that).</summary>
    public static ModelAttachmentSpec? Parse(JsonNode? node)
    {
        if (node is not JsonObject o || LinkProperty(EntityJson.Str(o["link"])) is not { } link || EntityJson.Str(o["folder"]) is not { } folder || !FolderName.IsMatch(folder)) return null;
        var profile = EntityJson.Str(o["profile"]) ?? DefaultProfile;
        if (!FileUploadAction.ProfileNames.Contains(profile, StringComparer.Ordinal)) return null;
        int? limit = o["maxFileMb"] is JsonValue v && v.TryGetValue<int>(out var mb) && mb is >= 1 and <= MaxFileMb ? mb : null;
        return new ModelAttachmentSpec(link.Name, folder, profile, limit, o[AccessProperty] as JsonObject);
    }

    /// <summary>The spec of the published model payload <paramref name="payloadJson"/>; null when it declares none.</summary>
    public static ModelAttachmentSpec? Of(string? payloadJson)
        => Parse(NodeOf(payloadJson));

    private static JsonNode? NodeOf(string? payloadJson)
        => string.IsNullOrEmpty(payloadJson) || !payloadJson.Contains("\"" + Property + "\"", StringComparison.Ordinal) ? null : (JsonNode.Parse(payloadJson) as JsonObject)?[Property];

    /// <summary>SCRUM-1417: the files the model <paramref name="model"/> has without a link column; null when it has none.</summary>
    public static ModelFileHolder? HolderOf(string model, string? payloadJson)
        => RecordSql.IsModelKey(model, out _, out _) && NodeOf(payloadJson) is JsonObject o && (Names(o[FieldsProperty]) is { Count: > 0 } || o[OwnProperty] is JsonArray)
            ? new ModelFileHolder(model, Names(o[FieldsProperty]) ?? [], Names(o[OwnProperty]), o[AccessProperty] as JsonObject) : null;

    private static List<string>? Names(JsonNode? node) => node is JsonArray list ? list.Select(EntityJson.Str).OfType<string>().ToList() : null;

    /// <summary>
    /// The start check of a model's <c>attachments</c> (pointers under <c>/attachments</c>): <c>link</c> a nullable whole-number column of the file table that keys an owning record,
    /// <c>folder</c> a logical folder (lower-case letters, digits, / _ -), <c>profile</c> an upload profile, <c>maxFileMb</c> a whole number from 1 to 500, <c>access</c> a row access of <paramref name="type"/>.
    /// SCRUM-1417: or, without a link column, <c>fields</c> (number or lookup fields) or <c>own</c> (link columns), with <c>access</c> only.
    /// </summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        const string at = "/" + Property;
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "attachments is { link, folder, profile, maxFileMb, access }, { fields, access } or { own, access }.")); return; }
        foreach (var (name, _) in o)
            if (!Allowed.Contains(name)) errors.Add(new(at + "/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of attachments (link, folder, profile, maxFileMb, access, fields, own)."));
        RecordRowAccess.Validate(o[AccessProperty], type, errors, $"{at}/{AccessProperty}");
        if (o[FieldsProperty] is not null || o[OwnProperty] is not null)
        {
            var name = o[FieldsProperty] is not null ? FieldsProperty : OwnProperty;
            foreach (var (other, _) in o)
                if (other != name && other != AccessProperty && Allowed.Contains(other)) errors.Add(new($"{at}/{other}", "unknown-property", "Def_Err_UnknownProperty", $"attachments with {name} has only access besides."));
            if (o[name] is not JsonArray list || name == FieldsProperty && list.Count == 0) { errors.Add(new($"{at}/{name}", "wrong-type", "Def_Err_Type", $"{name} is a list of names.")); return; }
            for (var i = 0; i < list.Count; i++)
                if (name == FieldsProperty ? type.Field(EntityJson.Str(list[i]) ?? "") is not { Type: "number" or "lookup" } : LinkProperty(EntityJson.Str(list[i])) is null)
                    errors.Add(new($"{at}/{name}/{i}", "unknown-field", "Def_Err_UnknownField", name == FieldsProperty ? "fields names number or lookup fields of the model that hold the number of a file."
                        : "own names columns of the attachment table that hold a record's id (nullable whole-number columns such as IntakeProjectId)."));
            return;
        }
        if (LinkProperty(EntityJson.Str(o["link"])) is null)
            errors.Add(new(at + "/link", "unknown-field", "Def_Err_UnknownField", "link is the column of the attachment table that holds the record's id (a nullable whole-number column such as DocumentId)."));
        if (EntityJson.Str(o["folder"]) is not { } folder || !FolderName.IsMatch(folder))
            errors.Add(new(at + "/folder", "invalid-folder", "Def_Err_Type", "folder is a logical folder of lower-case letters, digits, / _ - (for example docs/files)."));
        if (o["profile"] is { } profile && (EntityJson.Str(profile) is not { } p || !FileUploadAction.ProfileNames.Contains(p, StringComparer.Ordinal)))
            errors.Add(new(at + "/profile", "unknown-profile", "Def_Err_Type", $"profile is one of: {string.Join(", ", FileUploadAction.ProfileNames)}."));
        if (o["maxFileMb"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var mb) && mb is >= 1 and <= MaxFileMb))
            errors.Add(new(at + "/maxFileMb", "range", "Def_Err_Range", $"maxFileMb is a whole number from 1 to {MaxFileMb}."));
    }

    /// <summary>The record id the file holds in the link column <paramref name="link"/>; null when the column is empty or not a link.</summary>
    public static int? LinkOf(IStoredFile attachment, string link) => LinkProperty(link)?.GetValue(attachment) as int?;

    /// <summary>
    /// SCRUM-1402: whether the file fills a foreign key of the file table to an owning record, other than the columns <paramref name="facts"/> that name no owner (<c>own</c>). When no published
    /// model has claimed such a file (its module is switched off, or the model is not published), nobody can say who may read the record, so the file is closed.
    /// </summary>
    public static bool HasRecord(Microsoft.EntityFrameworkCore.Metadata.IModel model, IStoredFile attachment, IReadOnlyCollection<string> facts)
        => model.FindEntityType(FileType)!.GetForeignKeys().SelectMany(k => k.Properties).Any(p => !facts.Contains(p.Name) && LinkOf(attachment, p.Name) is not null);

    /// <summary>
    /// The records that own <paramref name="attachment"/> by the models that declare attachments (model key, record id): one for each published model whose link column the file fills.
    /// Pure: <paramref name="models"/> are (model key, published payload).
    /// </summary>
    public static IReadOnlyList<(string Model, int Id, ModelAttachmentSpec Spec)> Owners(IStoredFile attachment, IEnumerable<(string Key, string PayloadJson)> models)
    {
        var owners = new List<(string, int, ModelAttachmentSpec)>();
        foreach (var (key, payload) in models)
            if (RecordSql.IsModelKey(key, out _, out _) && Of(payload) is { } spec && LinkOf(attachment, spec.Link) is { } id) owners.Add((key, id, spec));
        return owners;
    }

    /// <summary>The spec of the published model <paramref name="modelKey"/>; null when it is not published or declares none.</summary>
    public static async Task<ModelAttachmentSpec?> SpecAsync(IServiceProvider services, string? modelKey, CancellationToken ct)
        => RecordSql.IsModelKey(modelKey, out _, out _) && await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Model, modelKey!, "core", ct) is { } model
            ? Of(model.PayloadJson) : null;

    /// <summary>
    /// Whether the user may read the record <paramref name="id"/> of the model <paramref name="modelKey"/>: the model's read right (and its read roles and grants), then the record exists, was
    /// not removed (SCRUM-1402) and its row access shows it to the user. The same checks as the record's own reads (RecordAccess.ReadGateAsync, RecordRowAccess.CanSeeAsync).
    /// </summary>
    public static async Task<bool> MayReadRecordAsync(IServiceProvider services, string modelKey, int id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var (type, may) = await RecordAccess.ReadGateAsync(services, new Dictionary<string, string?> { ["recordType"] = modelKey }, roles, ct);
        if (type is not { IsModel: true } || !may) return false;
        var db = services.GetRequiredService<PEMSDbContext>();
        return IsThere(await RecordFields.RowAsync(db, type, id, ct)) && await RecordRowAccess.CanSeeAsync(db, type, id, roles, userName, ct);
    }

    /// <summary>
    /// SCRUM-1415: whether the user may open a file of the record <paramref name="id"/> of the model <paramref name="modelKey"/>; null when the model has no such record. By the model's
    /// <c>access</c> of its files when it has one, which decides alone; else by the read of the record (<see cref="MayReadRecordAsync"/>). The files of a removed record are closed.
    /// </summary>
    public static async Task<bool?> MayOpenFileAsync(IServiceProvider services, string modelKey, JsonObject? access, int id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        if (await FileReaderAsync(services, modelKey, access, roles, ct) is not { } type) return false;
        var db = services.GetRequiredService<PEMSDbContext>();
        return await RecordFields.RowAsync(db, type, id, ct) is not { } row ? null : IsThere(row) && await RecordRowAccess.CanSeeAsync(db, type, id, roles, userName, ct);
    }

    /// <summary>The model as the reader of its files sees it: under its <paramref name="access"/> of the files, else under its own read right and row access; null when the reader may open none.</summary>
    private static async Task<RecordType?> FileReaderAsync(IServiceProvider services, string modelKey, JsonObject? access, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (access is null) return await RecordAccess.ReadGateAsync(services, new Dictionary<string, string?> { ["recordType"] = modelKey }, roles, ct) is ({ IsModel: true } read, true) ? read : null;
        return await services.GetRequiredService<RecordTypeRegistry>().GetAsync(modelKey, ct) is { IsModel: true } type
            ? await RecordRowAccess.BindAsync(services, RecordRowAccess.With(type, access), roles, ct) : null;
    }

    /// <summary>
    /// SCRUM-1417: whether a record of <paramref name="holder"/> holds the file <paramref name="id"/> in one of its fields, and whether the user may open it: one such record that is not removed and
    /// that they may read is enough.
    /// </summary>
    public static async Task<(bool Held, bool May)> HeldAsync(IServiceProvider services, ModelFileHolder holder, int id, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        if (holder.Fields.Count == 0 || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(holder.Model, ct) is not { IsModel: true } type) return (false, false);
        var db = services.GetRequiredService<PEMSDbContext>();
        var holds = new JsonObject { [RecordRowAccess.Or] = new JsonArray(holder.Fields.Select(f => (JsonNode)new JsonObject { [f] = id }).ToArray()) };
        if (!await RecordRowAccess.AnyAsync(db, RecordAccess.EveryRow(type), holds, [], null, ct)) return (false, false);
        holds["is-active"] = true;
        return (true, await FileReaderAsync(services, holder.Model, holder.Access, roles, ct) is { } reader && await RecordRowAccess.AnyAsync(db, reader, holds, roles, userName, ct));
    }

    /// <summary>SCRUM-1417: whether the model is the one of the file table, whose rows are the files themselves.</summary>
    public static bool IsFileModel(PEMSDbContext db, string modelKey)
        => ModelAdoptions.TableOf(modelKey) is { } table && table.Table == RecordRowAccess.EntityTable(db.Model, FileType.Name)?.Table;

    /// <summary>Whether the row exists and is active; a model without <c>is-active</c> has no removed rows.</summary>
    public static bool IsThere(IReadOnlyDictionary<string, object?>? row) => row is not null && row.GetValueOrDefault("is-active") is not false;

    /// <summary>The active files of the record <paramref name="id"/> in its link column, oldest first (the order of the old lists), one page of them, and how many there are.</summary>
    public static Task<(IReadOnlyList<object> Items, int Total)> FilesAsync(PEMSDbContext db, ModelAttachmentSpec spec, int id, int page, int pageSize, CancellationToken ct)
        => (Task<(IReadOnlyList<object> Items, int Total)>)FilesOfType.Invoke(null, [db, spec, id, page, pageSize, ct])!;

    private static readonly MethodInfo FilesOfType = typeof(ModelAttachments).GetMethod(nameof(ReadFilesAsync), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(FileType);

    private static async Task<(IReadOnlyList<object> Items, int Total)> ReadFilesAsync<TFile>(PEMSDbContext db, ModelAttachmentSpec spec, int id, int page, int pageSize, CancellationToken ct)
        where TFile : class, IStoredFile
    {
        var files = db.Set<TFile>().AsNoTracking().Where(a => EF.Property<int?>(a, spec.Link) == id && a.IsActive);
        var total = await files.CountAsync(ct);
        var rows = await files.OrderBy(a => a.UploadDate).ThenBy(a => a.AttachmentId).Skip((Math.Max(1, page) - 1) * pageSize).Take(pageSize)
            .Select(a => new { attachmentId = a.AttachmentId, fileName = a.FileName, fileSize = a.FileSize, uploadDate = a.UploadDate }).ToListAsync(ct);
        return (rows.Cast<object>().ToList(), total);
    }

    /// <summary>The profile of the upload guard for a profile name of the spec.</summary>
    public static UploadProfile? ProfileOf(string profile)
        => FileUploadAction.ProfileNames.Contains(profile, StringComparer.Ordinal) && Enum.TryParse<UploadProfile>(profile, ignoreCase: true, out var p) ? p : null;

    private static TranslatableText Text(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    // the refusals of the old upload path (operation.invoke with "upload"), word for word
    public static readonly TranslatableText NotSetUp = Text("The action is not set up.", "کنش درست تنظیم نشده است.");
    public static readonly TranslatableText ChooseFile = Text("Choose a file.", "یک فایل انتخاب کنید.");
    public static readonly TranslatableText NotAllowed = Text("You may not do this.", "اجازه‌ی انجام این کار را ندارید.");
    public static readonly TranslatableText RecordGone = Text("The record no longer exists.", "رکورد دیگر وجود ندارد.");
    public static TranslatableText TooLarge(string fileName, int mb) => Text($"File {fileName} is larger than {mb} MB.", $"حجم فایل {fileName} بیش از {mb} مگابایت است.");
    public static TranslatableText Refused(string fileName, string? error) => Text($"File {fileName} was refused ({error}).", $"فایل {fileName} رد شد ({error}).");

    /// <summary>
    /// The stored name of an upload: the name typed in the definition's name field (its last path part), else the name the upload guard gave the chosen file. A form may ask for the name
    /// with its extension; with no typed name the file keeps its own name.
    /// </summary>
    public static string NameOf(string? typed, string? checkedName, string uploadedName)
        => !string.IsNullOrWhiteSpace(typed) && UploadPolicy.SafeFileName(typed) is { Length: > 0 } given ? given : checkedName ?? UploadPolicy.SafeFileName(uploadedName);
}

/// <summary>
/// <c>record-attachments</c>: the files of one record of a model with <c>attachments</c>. Parameters: <c>recordType</c> (the model, <c>m.x</c>). The record is the grid filter <c>id</c>
/// (<c>/d/{key}?f.id=12</c>); without one there are no rows. The model's read right is the gate; a record the user may not see (row access) or that does not exist has no files.
/// Rows: <c>attachmentId</c>, <c>fileName</c>, <c>fileSize</c>, <c>uploadDate</c>, oldest first; the download is <c>/Files/Download/{attachmentId}</c>.
/// </summary>
public sealed class RecordAttachmentsProvider(IServiceScopeFactory scopes) : IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const string ProviderKey = "record-attachments";

    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public Task<bool> MayAsync(GridDataRequest request, CancellationToken ct) => RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (name, _) in parameters ?? [])
            if (name != "recordType") errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a setting of {ProviderKey}; it takes recordType."));
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]), out _, out _))
            errors.Add(new("/recordType", "required", "Def_Err_Required", "recordType is the address of the model (m.x) whose attachments are listed."));
        return errors;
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
        var spec = await ModelAttachments.SpecAsync(services, type.Key, ct) ?? throw new PEMS.Application.Grids.GridQueryException("the model declares no attachments");
        if (RecordId(request.Grid) is not { } id || !await ModelAttachments.MayReadRecordAsync(services, type.Key, id, request.Roles, request.UserName, ct)) return (Array.Empty<object>(), 0);
        return await ModelAttachments.FilesAsync(services.GetRequiredService<PEMSDbContext>(), spec, id, request.Grid.Page, request.Grid.PageSize, ct);
    }
}

/// <summary>
/// <c>record.attach</c>: one posted file added to a record of a model with <c>attachments</c>. Parameters: <c>recordType</c> (the model, <c>m.x</c>), <c>id</c> (the posted value with the
/// record id, default <c>id</c>), <c>file</c> (the form field of the file, default <c>file</c>), <c>nameField</c> (optional: a posted text with the name to store, extension included).
/// In the old order: a file is chosen, it fits the model's limit, the upload guard accepts it for the model's profile; then the record must exist and be readable by the user (the model's
/// read right and row access); then the file is stored in the model's folder by the storage provider and its row written (the link column, the user's employee, local time, the AI status
/// NotApplicable, the plain byte type), as the old upload of a module function wrote it. Returns <c>attachmentId</c>. The definition's own permission and <c>success</c>/<c>redirect</c> say the rest.
/// </summary>
public sealed class RecordAttachAction(IUploadGuard guard, IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.attach";
    private static readonly System.Text.RegularExpressions.Regex FieldName = new("^[A-Za-z][A-Za-z0-9_.-]{0,60}$", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:record.attach");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (name, _) in parameters ?? [])
            if (!Allowed.Contains(name)) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a setting of {HandlerKey}; it takes recordType, id, file, nameField, multiple, optional, maxFiles, role, official and hash."));
        foreach (var name in new[] { "multiple", "optional", "official", "hash" })   // SCRUM-1080
            if (parameters?[name] is { } on && !(on is JsonValue onValue && onValue.TryGetValue<bool>(out _))) errors.Add(new("/" + name, "wrong-type", "Def_Err_Type", $"{name} is true or false."));
        if (parameters?["role"] is { } role && EntityJson.Str(role) is not { Length: > 0 and <= 30 }) errors.Add(new("/role", "wrong-type", "Def_Err_Type", "role is a text of 1 to 30 characters: what the file is of the record."));   // SCRUM-1130
        if (parameters?["maxFiles"] is { } most && !(most is JsonValue mv && mv.TryGetValue<int>(out var n) && n is >= 1 and <= 100)) errors.Add(new("/maxFiles", "range", "Def_Err_Range", "maxFiles is a whole number from 1 to 100."));
        if (!RecordSql.IsModelKey(EntityJson.Str(parameters?["recordType"]), out _, out _))
            errors.Add(new("/recordType", "required", "Def_Err_Required", "recordType is the address of the model (m.x) whose record gets the file."));
        foreach (var name in new[] { "id", "file", "nameField" })
            if (parameters?[name] is { } node && (EntityJson.Str(node) is not { } text || !FieldName.IsMatch(text)))
                errors.Add(new("/" + name, "invalid-field", "Def_Err_Type", $"{name} is the name of a posted form field."));
        return errors;
    }

    /// <summary>The run's first check, asked by the executor too: the model's read right (its row access is asked for the record itself).</summary>
    public Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
        => RecordAccess.MayReadAsync(scopes, new Dictionary<string, string?> { ["recordType"] = EntityJson.Str(invocation.Parameters?["recordType"]) }, invocation.Roles, ct);

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (ValidateParameters(p).Count > 0) return ActionOutcome.Refused(ModelAttachments.NotSetUp);
        if (!await MayAsync(invocation, ct)) return ActionOutcome.Refused(ModelAttachments.NotAllowed);
        var modelKey = EntityJson.Str(p!["recordType"])!;
        var fileField = EntityJson.Str(p["file"]) ?? "file";

        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (await ModelAttachments.SpecAsync(services, modelKey, ct) is not { } spec || ModelAttachments.ProfileOf(spec.Profile) is not { } profile)
            return ActionOutcome.Refused(ModelAttachments.NotSetUp);

        // SCRUM-1080: "multiple": true stores every file of the field, "optional": true does nothing without one; all are checked before the first is stored
        static bool On(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var on) && on;
        var files = (invocation.Files ?? []).Where(f => f.Field == fileField && f.Length > 0).Take(On(p["multiple"]) ? int.MaxValue : 1).ToList();
        if (files.Count == 0) return On(p["optional"]) ? ActionOutcome.Done(returned: new Dictionary<string, string?> { ["attachmentId"] = "" }) : ActionOutcome.Refused(fileField, ModelAttachments.ChooseFile);
        if (p["maxFiles"] is JsonValue limit && limit.TryGetValue<int>(out var most) && files.Count > most)   // SCRUM-1130
            return ActionOutcome.Refused(fileField, TranslatableText.Of(("en", $"At most {most} files are allowed."), ("fa", $"حداکثر {most} فایل مجاز است.")));
        var names = new List<string>();
        foreach (var file in files)
        {
            if (spec.MaxFileMb is { } limitMb && file.Length > limitMb * 1024L * 1024L) return ActionOutcome.Refused(fileField, ModelAttachments.TooLarge(file.FileName, limitMb));
            var check = await guard.CheckAsync(profile, file.FileName, file.ContentType, file.Length, file.Open, ct);
            if (!check.Ok) return ActionOutcome.Refused(fileField, ModelAttachments.Refused(file.FileName, check.Error));
            names.Add(check.FileName ?? file.FileName);
        }

        var posted = invocation.Values.GetValueOrDefault(EntityJson.Str(p["id"]) ?? "id");
        if (RecordLookups.Id(posted is null ? null : FormEngine.NormalizeDigits(posted.Trim())) is not { } id
            || !await ModelAttachments.MayReadRecordAsync(services, modelKey, id, invocation.Roles, invocation.UserName, ct))
            return ActionOutcome.Refused(ModelAttachments.RecordGone);

        var db = services.GetRequiredService<PEMSDbContext>();
        var by = (await EntityUser.OfAsync(db, invocation.UserName, ct)).EmployeeId;
        var stored = 0;
        foreach (var (file, checkedName) in files.Zip(names))
        {
            var name = ModelAttachments.NameOf(files.Count == 1 && EntityJson.Str(p["nameField"]) is { } nameField ? invocation.Values.GetValueOrDefault(nameField) : null, checkedName, file.FileName);
            string key;
            string? hash = null;
            if (On(p["hash"])) await using (var content = file.Open()) hash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(content, ct));   // SCRUM-1130
            await using (var stream = file.Open()) key = await services.GetRequiredService<IFileStorageService>().SaveAsync(spec.Folder, name, stream);

            var row = ModelAttachments.NewFile();
            (row.FileName, row.FileExtension, row.FilePath, row.FileSize, row.MimeType) = (name, Path.GetExtension(name), key, file.Length, "application/octet-stream");
            (row.UploadedById, row.UploadDate, row.IsActive, row.AIStatus) = (by, DateTime.Now, true, "NotApplicable");
            (row.FileRole, row.IsOfficial, row.FileHash) = (EntityJson.Str(p["role"]), On(p["official"]), hash);
            ModelAttachments.LinkProperty(spec.Link)!.SetValue(row, (int?)id);
            db.Add(row);
            await db.SaveChangesAsync(ct);
            stored = row.AttachmentId;
        }
        return ActionOutcome.Done(returned: new Dictionary<string, string?> { ["attachmentId"] = stored.ToString(CultureInfo.InvariantCulture) });
    }
}

/// <summary>
/// The decision of <c>/Files/Download</c> and <c>/Files/Preview</c> for a file that a model owns: a file whose link column a published model declares (<c>attachments.link</c>) opens for
/// whoever may read that record (<see cref="ModelAttachments.MayReadRecordAsync"/>); when several models claim it, every one must allow it. SCRUM-1417: a file no link column ties to a record is the
/// file of the records that hold its number (<c>attachments.fields</c>), else a record of its own (<c>attachments.own</c>); a file no published model opens stays closed. Scoped: it reads with the
/// request's services.
/// </summary>
public sealed class ModelAttachmentAccess(IServiceProvider services)
{
    /// <summary>SCRUM-1417: whether the user may open the file. Closed unless a published model says it is its own and opens it.</summary>
    public async Task<bool> MayOpenAsync(IStoredFile attachment, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        if (await MayReadAsync(attachment, roles, userName, ct) is { } linked) return linked;
        var db = services.GetRequiredService<PEMSDbContext>();
        var holders = (await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct))
            .Select(m => ModelAttachments.HolderOf(m.Key, m.PayloadJson)).OfType<ModelFileHolder>().ToList();
        var files = holders.Where(h => h.Own is not null && ModelAttachments.IsFileModel(db, h.Model)).ToList();
        // SCRUM-1402: the file of a record whose model is not served (its module is switched off, the model is not published)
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
            if (await ModelAttachments.MayOpenFileAsync(services, holder.Model, holder.Access, attachment.AttachmentId, roles, userName, ct) == true) return true;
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
