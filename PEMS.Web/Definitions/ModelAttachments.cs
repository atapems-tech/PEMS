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

// the files of a record are a part of its model. The platform keeps every business file in one table (the class flagged IStoredFile), with one nullable
// key column per owning table (DocumentId, LetterId, TechnicalQueryId, ...). A model names the column that holds its record's id and the storage folder:
//   "attachments": { "link": "TechnicalQueryId", "folder": "tq", "profile": "attachment", "maxFileMb": 20 }
// (sectioned: storage.attachments). Three engine parts read it, none knows a module:
//   - the grid provider record-attachments lists the active files of one record (?f.id=), for whoever may read that record (the model's read right, then its
//   row access);
//   - the handler record.attach stores one posted file through the upload guard (the model's profile and limit) and the storage provider (the model's folder),
//   and writes its row;
//   - ModelAttachmentAccess answers /Files/Download and /Files/Preview for a file whose link column a model declares: the same read right and row access, else
//   403.
// "access" opens the files by a rule of their own, in the words of rowAccess, where they are not read by whoever reads the record:
//   "access": { "rules": [ { "permission": "Shop.ViewAllBranches" }, { "everyone": true, "where": { "branch": "$userDisciplines" } } ] }
// two more ways a model says which files are its own, and with them every file of the platform is closed unless a model opens it:
//   "attachments": { "fields": [ "attachment", "reply-attachment" ] } the fields of its records that hold the number of a file (a comment and its reply): it
//   opens for whoever may read the record
//   "attachments": { "own": [ "IntakeProjectId" ] } the model of the file table itself: a file no record holds is a record of its own; the listed link columns
//   are facts of the file, not its owner
// The texts of a refusal are the old upload path's (operation.invoke with upload), word for word.

/// <summary>The <c>attachments</c> of a model: the link column of the file table that holds the record's id, the storage folder, the upload profile, its own
/// size limit (null: the setting's) and the rule that opens a file (<c>access</c>, null: whoever may read the record).</summary>
public sealed record ModelAttachmentSpec(string Link, string Folder, string Profile, int? MaxFileMb, JsonObject? Access = null);

/// <summary>
/// the files a model has without a link column: the <see cref="Fields"/> of its records that hold the number of a file, or (<see cref="Own"/>, null when it is
/// not that model) the model of the file table, with the link columns that are facts of a file and not its owner. <see cref="Access"/> as in
/// <see cref="ModelAttachmentSpec"/>.
/// </summary>
public sealed record ModelFileHolder(string Model, IReadOnlyList<string> Fields, IReadOnlyList<string>? Own, JsonObject? Access);

public static class ModelAttachments
{
    /// <summary>The model property (flat) and the property of the <c>storage</c> section (sectioned).</summary>
    public const string Property = "attachments";

    /// <summary>The property with the rule that opens a file.</summary>
    public const string AccessProperty = "access";

    /// <summary>The fields that hold the number of a file, and the mark of the model of the file table (<see cref="ModelFileHolder"/>).</summary>
    public const string FieldsProperty = "fields", OwnProperty = "own";

    /// <summary>The profile when the model names none.</summary>
    public const string DefaultProfile = "attachment";

    /// <summary>The largest <c>maxFileMb</c> a model may set (the limit of <c>file.upload</c>).</summary>
    public const int MaxFileMb = 500;

    private static readonly System.Text.RegularExpressions.Regex FolderName = new("^[a-z0-9][a-z0-9/_-]{0,60}$",
        System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("model.attachments");

    /// <summary>The class of the file table: the one that says it is one (<see cref="IStoredFile"/>).</summary>
    private static readonly Type FileType = typeof(IStoredFile).Assembly.GetTypes()
        .Single(t => t is { IsClass: true, IsAbstract: false } && typeof(IStoredFile).IsAssignableFrom(t));

    // the columns of the file table that are not the key of an owning record
    private static readonly HashSet<string> NotLinks = new(StringComparer.Ordinal) { nameof(IStoredFile.AttachmentId), nameof(IStoredFile.UploadedById) };

    /// <summary>A new, empty row of the file table.</summary>
    public static IStoredFile NewFile() => (IStoredFile)Activator.CreateInstance(FileType)!;

    /// <summary>The nullable whole-number property of the file table named <paramref name="link"/> that may hold an owning record's id; null when there is
    /// none.</summary>
    public static PropertyInfo? LinkProperty(string? link)
        => link is null || NotLinks.Contains(link) ? null
            : FileType.GetProperty(link, BindingFlags.Public | BindingFlags.Instance) is { PropertyType: var t, CanRead: true, CanWrite: true } p
                && t == typeof(int?) ? p : null;

    /// <summary>The spec of a valid <c>attachments</c> node; null when the model has none (or it is not valid: the start check refuses that).</summary>
    public static ModelAttachmentSpec? Parse(JsonNode? node)
    {
        if (node is not JsonObject o || LinkProperty(Str(o["link"])) is not { } link || Str(o["folder"]) is not { } folder || !FolderName.IsMatch(folder))
            return null;
        var profile = Str(o["profile"]) ?? DefaultProfile;
        if (!FileUploadAction.ProfileNames.Contains(profile, StringComparer.Ordinal)) return null;
        int? limit = o["maxFileMb"] is JsonValue v && v.TryGetValue<int>(out var mb) && mb is >= 1 and <= MaxFileMb ? mb : null;
        return new ModelAttachmentSpec(link.Name, folder, profile, limit, o[AccessProperty] as JsonObject);
    }

    /// <summary>The spec of the published model payload <paramref name="payloadJson"/>; null when it declares none.</summary>
    public static ModelAttachmentSpec? Of(string? payloadJson)
        => Parse(NodeOf(payloadJson));

    private static JsonNode? NodeOf(string? payloadJson)
        => string.IsNullOrEmpty(payloadJson) || !payloadJson.Contains("\"" + Property + "\"", StringComparison.Ordinal) ? null
            : (JsonNode.Parse(payloadJson) as JsonObject)?[Property];

    /// <summary>The files the model <paramref name="model"/> has without a link column; null when it has none.</summary>
    public static ModelFileHolder? HolderOf(string model, string? payloadJson)
        => RecordSql.IsModelKey(model, out _, out _) && NodeOf(payloadJson) is JsonObject o
            && (Names(o[FieldsProperty]) is { Count: > 0 } || o[OwnProperty] is JsonArray)
            ? new ModelFileHolder(model, Names(o[FieldsProperty]) ?? [], Names(o[OwnProperty]), o[AccessProperty] as JsonObject) : null;

    private static List<string>? Names(JsonNode? node) => node is JsonArray list ? list.Select(Str).OfType<string>().ToList() : null;

    /// <summary>
    /// The start check of a model's <c>attachments</c> (pointers under <c>/attachments</c>): <c>link</c> a nullable whole-number column of the file table that
    /// keys an owning record, <c>folder</c> a logical folder (lower-case letters, digits, / _ -), <c>profile</c> an upload profile, <c>maxFileMb</c> a whole
    /// number from 1 to 500, <c>access</c> a row access of <paramref name="type"/>. or, without a link column, <c>fields</c> (number or lookup fields) or
    /// <c>own</c> (link columns), with <c>access</c> only.
    /// </summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        const string at = "/" + Property;
        if (node is null) return;
        if (node is not JsonObject o)
            { errors.WrongType(at, "attachments is { link, folder, profile, maxFileMb, access }, { fields, access } or { own, access }."); return; }
        errors.ExpectOnly(o, Allowed, at, "a property of attachments (link, folder, profile, maxFileMb, access, fields, own)");
        RecordRowAccess.Validate(o[AccessProperty], type, errors, $"{at}/{AccessProperty}");
        if (o[FieldsProperty] is not null || o[OwnProperty] is not null)
        {
            ValidateHolder(o, o[FieldsProperty] is not null, type, errors, at);
            return;
        }
        if (LinkProperty(Str(o["link"])) is null)
            errors.UnknownField(at + "/link",
                "link is the column of the attachment table that holds the record's id (a nullable whole-number column such as DocumentId).");
        if (Str(o["folder"]) is not { } folder || !FolderName.IsMatch(folder))
            errors.Add(new(at + "/folder", "invalid-folder", "Def_Err_Type",
                "folder is a logical folder of lower-case letters, digits, / _ - (for example docs/files)."));
        if (o["profile"] is { } profile && !IsOneOf(profile, FileUploadAction.ProfileNames))
            errors.Add(new(at + "/profile", "unknown-profile", "Def_Err_Type", $"profile is one of: {string.Join(", ", FileUploadAction.ProfileNames)}."));
        errors.ExpectRange(o["maxFileMb"], 1, MaxFileMb, at + "/maxFileMb", $"maxFileMb is a whole number from 1 to {MaxFileMb}.");
    }

    /// <summary>A model whose records hold files in <paramref name="fields"/> of their own, or a file model that names the link columns that own
    /// nothing.</summary>
    private static void ValidateHolder(JsonObject o, bool fields, RecordType type, List<DefinitionFieldError> errors, string at)
    {
        var name = fields ? FieldsProperty : OwnProperty;
        foreach (var other in o.Select(p => p.Key).Where(p => p != name && p != AccessProperty && Allowed.Contains(p)))
            errors.Unknown($"{at}/{other}", $"attachments with {name} has only access besides.");
        if (o[name] is not JsonArray list || fields && list.Count == 0) { errors.WrongType($"{at}/{name}", $"{name} is a list of names."); return; }
        for (var i = 0; i < list.Count; i++)
        {
            var column = Str(list[i]);
            if (fields && type.Field(column ?? "") is not { Type: "number" or "lookup" })
                errors.UnknownField($"{at}/{name}/{i}", "fields names number or lookup fields of the model that hold the number of a file.");
            if (!fields && LinkProperty(column) is null)
                errors.UnknownField($"{at}/{name}/{i}",
                    "own names columns of the attachment table that hold a record's id (nullable whole-number columns such as IntakeProjectId).");
        }
    }

    /// <summary>The record id the file holds in the link column <paramref name="link"/>; null when the column is empty or not a link.</summary>
    public static int? LinkOf(IStoredFile attachment, string link) => LinkProperty(link)?.GetValue(attachment) as int?;

    /// <summary>
    /// whether the file fills a foreign key of the file table to an owning record, other than the columns <paramref name="facts"/> that name no owner
    /// (<c>own</c>). When no published model has claimed such a file (its module is switched off, or the model is not published), nobody can say who may read
    /// the record, so the file is closed.
    /// </summary>
    public static bool HasRecord(Microsoft.EntityFrameworkCore.Metadata.IModel model, IStoredFile attachment, IReadOnlyCollection<string> facts)
        => model.FindEntityType(FileType)!.GetForeignKeys().SelectMany(k => k.Properties)
            .Any(p => !facts.Contains(p.Name) && LinkOf(attachment, p.Name) is not null);

    /// <summary>
    /// The records that own <paramref name="attachment"/> by the models that declare attachments (model key, record id): one for each published model whose
    /// link column the file fills.
    /// Pure: <paramref name="models"/> are (model key, published payload).
    /// </summary>
    public static IReadOnlyList<(string Model, int Id, ModelAttachmentSpec Spec)> Owners(IStoredFile attachment,
        IEnumerable<(string Key, string PayloadJson)> models)
    {
        var owners = new List<(string, int, ModelAttachmentSpec)>();
        foreach (var (key, payload) in models)
            if (RecordSql.IsModelKey(key, out _, out _) && Of(payload) is { } spec && LinkOf(attachment, spec.Link) is { } id) owners.Add((key, id, spec));
        return owners;
    }

    /// <summary>The spec of the published model <paramref name="modelKey"/>; null when it is not published or declares none.</summary>
    public static async Task<ModelAttachmentSpec?> SpecAsync(IServiceProvider services, string? modelKey, CancellationToken ct)
        => RecordSql.IsModelKey(modelKey, out _, out _)
            && await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Model, modelKey!, "core", ct) is { } model
            ? Of(model.PayloadJson) : null;

    /// <summary>
    /// Whether the user may read the record <paramref name="id"/> of the model <paramref name="modelKey"/>: the model's read right (and its read roles and
    /// grants), then the record exists, was not removed and its row access shows it to the user. The same checks as the record's own reads
    /// (RecordAccess.ReadGateAsync, RecordRowAccess.CanSeeAsync).
    /// </summary>
    public static async Task<bool> MayReadRecordAsync(IServiceProvider services, string modelKey, int id, IReadOnlyCollection<string> roles, string? userName,
        CancellationToken ct)
    {
        var (type, may) = await RecordAccess.ReadGateAsync(services, new Dictionary<string, string?> { ["recordType"] = modelKey }, roles, ct);
        if (type is not { IsModel: true } || !may) return false;
        var db = services.GetRequiredService<PEMSDbContext>();
        return IsThere(await RecordFields.RowAsync(db, type, id, ct)) && await RecordRowAccess.CanSeeAsync(db, type, id, roles, userName, ct);
    }

    /// <summary>
    /// whether the user may open a file of the record <paramref name="id"/> of the model <paramref name="modelKey"/>; null when the model has no such record.
    /// By the model's <c>access</c> of its files when it has one, which decides alone; else by the read of the record (<see cref="MayReadRecordAsync"/>). The
    /// files of a removed record are closed.
    /// </summary>
    public static async Task<bool?> MayOpenFileAsync(IServiceProvider services, string modelKey, JsonObject? access, int id, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        if (await FileReaderAsync(services, modelKey, access, roles, ct) is not { } type) return false;
        var db = services.GetRequiredService<PEMSDbContext>();
        return await RecordFields.RowAsync(db, type, id, ct) is not { } row ? null : IsThere(row)
            && await RecordRowAccess.CanSeeAsync(db, type, id, roles, userName, ct);
    }

    /// <summary>The model as the reader of its files sees it: under its <paramref name="access"/> of the files, else under its own read right and row access;
    /// null when the reader may open none.</summary>
    private static async Task<RecordType?> FileReaderAsync(IServiceProvider services, string modelKey, JsonObject? access, IReadOnlyCollection<string> roles,
        CancellationToken ct)
    {
        if (access is null)
            return await RecordAccess.ReadGateAsync(services, new Dictionary<string, string?> { ["recordType"] = modelKey }, roles,
                ct) is ({ IsModel: true } read, true) ? read : null;
        return await services.GetRequiredService<RecordTypeRegistry>().GetAsync(modelKey, ct) is { IsModel: true } type
            ? await RecordRowAccess.BindAsync(services, RecordRowAccess.With(type, access), roles, ct) : null;
    }

    /// <summary>
    /// whether a record of <paramref name="holder"/> holds the file <paramref name="id"/> in one of its fields, and whether the user may open it: one such
    /// record that is not removed and that they may read is enough.
    /// </summary>
    public static async Task<(bool Held, bool May)> HeldAsync(IServiceProvider services, ModelFileHolder holder, int id, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        if (holder.Fields.Count == 0 || await services.GetRequiredService<RecordTypeRegistry>().GetAsync(holder.Model, ct) is not { IsModel: true } type)
            return (false, false);
        var db = services.GetRequiredService<PEMSDbContext>();
        var holds = new JsonObject { [RecordRowAccess.Or] = new JsonArray(holder.Fields.Select(f => (JsonNode)new JsonObject { [f] = id }).ToArray()) };
        if (!await RecordRowAccess.AnyAsync(db, RecordAccess.EveryRow(type), holds, [], null, ct)) return (false, false);
        holds["is-active"] = true;
        return (true, await FileReaderAsync(services, holder.Model, holder.Access, roles, ct) is { } reader
            && await RecordRowAccess.AnyAsync(db, reader, holds, roles, userName, ct));
    }

    /// <summary>Whether the model is the one of the file table, whose rows are the files themselves.</summary>
    public static bool IsFileModel(PEMSDbContext db, string modelKey)
        => ModelAdoptions.TableOf(modelKey) is { } table && table.Table == RecordRowAccess.EntityTable(db.Model, FileType.Name)?.Table;

    /// <summary>Whether the row exists and is active; a model without <c>is-active</c> has no removed rows.</summary>
    public static bool IsThere(IReadOnlyDictionary<string, object?>? row) => row is not null && row.GetValueOrDefault("is-active") is not false;

    /// <summary>The active files of the record <paramref name="id"/> in its link column, oldest first (the order of the old lists), one page of them, and how
    /// many there are.</summary>
    public static Task<(IReadOnlyList<object> Items, int Total)> FilesAsync(PEMSDbContext db, ModelAttachmentSpec spec, int id, int page, int pageSize,
        CancellationToken ct)
        => (Task<(IReadOnlyList<object> Items, int Total)>)FilesOfType.Invoke(null, [db, spec, id, page, pageSize, ct])!;

    private static readonly MethodInfo FilesOfType = typeof(ModelAttachments)
        .GetMethod(nameof(ReadFilesAsync), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(FileType);

    private static async Task<(IReadOnlyList<object> Items, int Total)> ReadFilesAsync<TFile>(PEMSDbContext db, ModelAttachmentSpec spec, int id, int page,
        int pageSize, CancellationToken ct)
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
        => FileUploadAction.ProfileNames.Contains(profile, StringComparer.Ordinal) && Enum.TryParse<UploadProfile>(profile, ignoreCase: true, out var p) ? p
            : null;

    // the refusals of the old upload path (operation.invoke with "upload"), word for word
    public static readonly TranslatableText ChooseFile = Msg("Choose a file.", "یک فایل انتخاب کنید.");
    public static TranslatableText TooLarge(string fileName, int mb)
        => Msg($"File {fileName} is larger than {mb} MB.", $"حجم فایل {fileName} بیش از {mb} مگابایت است.");
    public static TranslatableText Refused(string fileName, string? error)
        => Msg($"File {fileName} was refused ({error}).", $"فایل {fileName} رد شد ({error}).");

    /// <summary>
    /// The stored name of an upload: the name typed in the definition's name field (its last path part), else the name the upload guard gave the chosen file. A
    /// form may ask for the name with its extension; with no typed name the file keeps its own name.
    /// </summary>
    public static string NameOf(string? typed, string? checkedName, string uploadedName)
        => !string.IsNullOrWhiteSpace(typed) && UploadPolicy.SafeFileName(typed) is { Length: > 0 } given ? given : checkedName
            ?? UploadPolicy.SafeFileName(uploadedName);
}
