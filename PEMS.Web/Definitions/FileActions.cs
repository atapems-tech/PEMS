using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using QuestPDF.Infrastructure;

namespace PEMS.Web.Definitions;

// SCRUM-596 (uploads) and SCRUM-615 (file results): a file that comes in and a file that goes out are settings of an action definition, not controller code. The upload pipeline of SCRUM-202 is reused as it is:
// the allow-list of the profile, the size limit, the content check and the malware-scan hook all run in IUploadGuard, and the file is stored by IFileStorageService (a generated name, never the user's).

/// <summary>A file of the request, for the action to read: the form field it came in, its name, declared type and size, and a way to open it.</summary>
public sealed record UploadedFile(string Field, string FileName, string? ContentType, long Length, Func<Stream> Open);

/// <summary>
/// A file an action produced for the user to download (SCRUM-615). SCRUM-1296: <paramref name="Inline"/> marks a file that may be shown in the page (<c>file.download</c> with <c>inline: true</c>);
/// only the GET route <c>GET /a/{key}</c> reads the mark, under the rule of <c>/Files/Preview</c>. The POST hosts (<c>POST /a/{key}</c>, the model API) ignore it and always send an attachment.
/// </summary>
public sealed record FileResult(Stream Content, string FileName, string ContentType, bool Inline = false)
{
    public FileResult(byte[] bytes, string fileName, string contentType, bool inline = false) : this(new MemoryStream(bytes, writable: false), fileName, contentType, inline) { }

    /// <summary>The whole file in memory; the answer to the user sends <see cref="Content"/> instead.</summary>
    public byte[] Bytes
    {
        get
        {
            Content.Position = 0;
            using var copy = new MemoryStream();
            Content.CopyTo(copy);
            return copy.ToArray();
        }
    }
}

public static class HostFiles
{
    /// <summary>The files of a multipart request (null when there are none).</summary>
    public static IReadOnlyList<UploadedFile>? From(HttpRequest request)
        => request.HasFormContentType && request.Form.Files.Count > 0
            ? request.Form.Files.Select(f => new UploadedFile(f.Name, f.FileName, f.ContentType, f.Length, f.OpenReadStream)).ToList()
            : null;
}

/// <summary>
/// <c>file.upload</c>: stores one uploaded file and returns <c>key</c>, <c>fileName</c>, <c>size</c>, <c>contentType</c> and <c>extension</c>, so a following step of <c>action.steps</c> (SCRUM-593, 594) can write them to a record.
/// Parameters: <c>field</c> (the form field of the file), <c>profile</c> (attachment, image, spreadsheet, csv or pdf), <c>folder</c> (logical folder, such as <c>docs/comments</c>), <c>maxFileMb</c> (a limit smaller than the setting), <c>required</c>.
/// </summary>
public sealed class FileUploadAction(IUploadGuard guard, IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "file.upload";
    private static readonly Regex Folder = new("^[a-z0-9][a-z0-9/_-]{0,60}$", RegexOptions.Compiled);
    private static readonly Regex FieldName = new("^[A-Za-z][A-Za-z0-9_.-]{0,60}$", RegexOptions.Compiled);

    private static readonly IReadOnlyDictionary<string, UploadProfile> Profiles = new Dictionary<string, UploadProfile>(StringComparer.Ordinal)
    {
        ["attachment"] = UploadProfile.Attachment, ["image"] = UploadProfile.Image, ["spreadsheet"] = UploadProfile.Spreadsheet, ["csv"] = UploadProfile.Csv, ["pdf"] = UploadProfile.Pdf,
    };

    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:file.upload");

    /// <summary>SCRUM-1296: the upload profiles a definition may name (a model file field's <c>profile</c> is checked against the same list).</summary>
    public static IReadOnlyCollection<string> ProfileNames => [.. Profiles.Keys];

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of file.upload."));
        if (EntityJson.Str(parameters?["field"]) is not { } field || !FieldName.IsMatch(field)) errors.Add(new("/field", "required", "Def_Err_Required", "field is the form field the file comes in."));
        if (EntityJson.Str(parameters?["profile"]) is not { } profile || !Profiles.ContainsKey(profile)) errors.Add(new("/profile", "unknown-profile", "Def_Err_Type", $"profile is one of: {string.Join(", ", Profiles.Keys)}."));
        if (EntityJson.Str(parameters?["folder"]) is not { } folder || !Folder.IsMatch(folder)) errors.Add(new("/folder", "invalid-folder", "Def_Err_Type", "folder is a logical folder of lower-case letters, digits, / _ - (for example shop/comments)."));
        if (parameters?["maxFileMb"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var mb) && mb is >= 1 and <= 500)) errors.Add(new("/maxFileMb", "range", "Def_Err_Range", "maxFileMb is a whole number from 1 to 500."));
        if (parameters?["required"] is { } req && !(req is JsonValue rv && rv.TryGetValue<bool>(out _))) errors.Add(new("/required", "wrong-type", "Def_Err_Type", "required is true or false."));
        return errors;
    }

    private static TranslatableText Text(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    internal static TranslatableText Reason(string error, string fileName, int maxMb) => error switch
    {
        UploadErrors.Empty => Text("The file is empty.", "فایل خالی است."),
        UploadErrors.TypeNotAllowed => Text($"File {fileName}: this file type is not allowed here.", $"فایل {fileName}: این نوع فایل در اینجا مجاز نیست."),
        UploadErrors.TooLarge => Text($"File {fileName} is larger than {maxMb} MB.", $"حجم فایل {fileName} بیش از {maxMb} مگابایت است."),
        UploadErrors.ContentMismatch => Text($"File {fileName}: the content does not match its type.", $"فایل {fileName}: محتوا با نوع فایل مطابقت ندارد."),
        UploadErrors.Infected => Text($"File {fileName} was refused by the virus scan.", $"فایل {fileName} توسط ضدویروس رد شد."),
        _ => Text($"File {fileName} could not be checked and was refused.", $"فایل {fileName} بررسی نشد و رد شد."),
    };

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var field = EntityJson.Str(p?["field"]);
        if (field is null || !Profiles.TryGetValue(EntityJson.Str(p?["profile"]) ?? "", out var profile) || EntityJson.Str(p?["folder"]) is not { } folder)
            return ActionOutcome.Refused(Text("The action is not set up.", "کنش درست تنظیم نشده است."));

        var file = invocation.Files?.FirstOrDefault(f => f.Field == field);
        var required = p?["required"] is JsonValue rv && rv.TryGetValue<bool>(out var r) && r;
        if (file is null)
            return required ? ActionOutcome.Refused(field, Text("Choose a file.", "یک فایل انتخاب کنید.")) : ActionOutcome.Done(returned: new Dictionary<string, string?> { ["key"] = "", ["fileName"] = "", ["size"] = "0", ["contentType"] = "", ["extension"] = "" });

        var limitMb = p?["maxFileMb"] is JsonValue mv && mv.TryGetValue<int>(out var mb) ? mb : 0;
        if (limitMb > 0 && file.Length > limitMb * 1024L * 1024L) return ActionOutcome.Refused(field, Reason(UploadErrors.TooLarge, file.FileName, limitMb));

        var check = await guard.CheckAsync(profile, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok) return ActionOutcome.Refused(field, Reason(check.Error ?? "", check.FileName ?? file.FileName, limitMb));

        using var scope = ActionScope.Open(scopes);
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
        string hash;
        await using (var content = file.Open()) hash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(content, ct));   // SCRUM-1069: the SHA-256 of the content, for a row that keeps it
        await using var stream = file.Open();
        var name = check.FileName ?? UploadPolicy.SafeFileName(file.FileName);
        var key = await storage.SaveAsync(folder, name, stream);
        return ActionOutcome.Done(returned: new Dictionary<string, string?>
        {
            ["key"] = key, ["fileName"] = name, ["size"] = file.Length.ToString(CultureInfo.InvariantCulture), ["contentType"] = UploadPolicy.ContentTypeFor(name), ["extension"] = Path.GetExtension(name), ["hash"] = hash,
        });
    }
}

/// <summary>
/// SCRUM-1173: <c>image.save</c>: an uploaded image, or a drawn signature sent as a PNG data URL, stored in the protected image store, and its URL written to a property of the
/// user's own row. Parameters:
/// <list type="bullet">
/// <item><c>field</c>: the form field (a file, or the data URL for <c>"source": "drawn"</c>);</item>
/// <item><c>source</c>: <c>"file"</c> (default; the upload guard with the image profile) or <c>"drawn"</c> (only PNG bytes);</item>
/// <item><c>folder</c>: a protected folder (profile-photos, signatures, letter-images);</item>
/// <item><c>row</c>: <c>{ "entity": "Employee", "property": "PhotoPath", "owner": "EmployeeId", "user": "employee" }</c>. The row is the one whose <c>owner</c> equals the
/// signed-in user's employee id (or user id), never an id from the input. Only the stored URL is written, to a text property that is not the key or the owner;</item>
/// <item><c>maxFileMb</c> (1-50, default 10); <c>noRow</c>: the fa/en message when the user has no such row;</item>
/// <item><c>inline</c>: true for a picture inside a text: it is stored and written to no row, so <c>row</c> is left out.</item>
/// </list>
/// Returns <c>url</c>.
/// </summary>
public sealed class ImageSaveAction(IUploadGuard guard, IServiceScopeFactory scopes, EntityCatalog catalog) : IActionHandler
{
    public const string HandlerKey = "image.save";
    private const string PngPrefix = "data:image/png;base64,";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:image.save");
    private static readonly HashSet<string> Folders = new(StringComparer.Ordinal) { ProtectedImageStore.ProfilePhotos, ProtectedImageStore.Signatures, ProtectedImageStore.LetterImages };
    private static readonly Regex FieldName = new("^[A-Za-z][A-Za-z0-9_.-]{0,60}$", RegexOptions.Compiled);

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static TranslatableText Text(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of image.save."));
        if (EntityJson.Str(parameters?["field"]) is not { } field || !FieldName.IsMatch(field)) errors.Add(new("/field", "required", "Def_Err_Required", "field is the form field the image comes in."));
        if (parameters?["source"] is { } source && EntityJson.Str(source) is not ("file" or "drawn")) errors.Add(new("/source", "wrong-type", "Def_Err_Type", "source is file or drawn."));
        if (EntityJson.Str(parameters?["folder"]) is not { } folder || !Folders.Contains(folder)) errors.Add(new("/folder", "invalid-folder", "Def_Err_Type", $"folder is one of: {string.Join(", ", Folders)}."));
        if (parameters?["maxFileMb"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var mb) && mb is >= 1 and <= 50)) errors.Add(new("/maxFileMb", "range", "Def_Err_Range", "maxFileMb is a whole number from 1 to 50."));
        if (parameters?["noRow"] is { } noRow) DataSourceDefinitionKind.CheckLabel(noRow, "/noRow", errors);
        if (parameters?["inline"] is { } inline)   // SCRUM-1080: a picture inside a text belongs to no row: it is only stored and its address is given
        {
            if (!(inline is JsonValue iv && iv.TryGetValue<bool>(out var only) && only) || parameters["row"] is not null || parameters["noRow"] is not null)
                errors.Add(new("/inline", "overlap", "Def_Err_Overlap", "inline is true, on a step without row and noRow: the picture is stored and its address returned."));
            return errors;
        }
        if (parameters?["row"] is not JsonObject row) { errors.Add(new("/row", "required", "Def_Err_Required", "row is { entity, property, owner, user }: the user's own row and the property the URL is written to.")); return errors; }
        var entity = catalog.Get(EntityJson.Str(row["entity"]));
        if (entity is null) { errors.Add(new("/row/entity", "unknown-entity", "Def_Err_UnknownEntity", "The entity is not registered.")); return errors; }
        var owner = EntityJson.Str(row["owner"]);
        var ownerType = owner is null ? null : entity.ClrType.GetProperty(owner)?.PropertyType;
        if (ownerType is null || (Nullable.GetUnderlyingType(ownerType) ?? ownerType) != typeof(int)) errors.Add(new("/row/owner", "unknown-field", "Def_Err_UnknownField", $"owner is a whole-number property of {entity.Name} holding the user's id."));
        if (row["user"] is { } user && EntityJson.Str(user) is not ("employee" or "user")) errors.Add(new("/row/user", "wrong-type", "Def_Err_Type", "user is employee or user."));
        var property = EntityJson.Str(row["property"]);
        if (property is null || property == entity.KeyProperty || property == owner || entity.ClrType.GetProperty(property)?.PropertyType != typeof(string) || entity.ClrType.GetProperty(property)!.SetMethod is null)
            errors.Add(new("/row/property", "unknown-field", "Def_Err_UnknownField", $"property is a text property of {entity.Name}, not its key or owner."));
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (ValidateParameters(p).Count > 0) return ActionOutcome.Refused(Text("The action is not set up.", "کنش درست تنظیم نشده است."));
        var field = EntityJson.Str(p!["field"])!;
        var folder = EntityJson.Str(p["folder"])!;
        var row = p["row"] as JsonObject;
        var entity = row is null ? null : catalog.Get(EntityJson.Str(row["entity"]))!;
        var drawn = EntityJson.Str(p["source"]) == "drawn";

        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        object? target = null;
        if (row is not null)
        {
        var user = await EntityUser.OfAsync(db, invocation.UserName, ct);
        var id = user.Of(EntityJson.Str(row["user"]) == "user" ? EntityUserKey.UserId : EntityUserKey.EmployeeId);
        target = id is null ? null : await (Task<object?>)typeof(ImageSaveAction).GetMethod(nameof(OwnRowAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(entity!.ClrType).Invoke(null, [db, EntityJson.Str(row["owner"])!, id.Value, ct])!;
        if (target is null)
            return ActionOutcome.Refused(p["noRow"]?.Deserialize<TranslatableText>(PemsJson.Options)
                ?? Text("No record of yours was found to save the image on.", "رکوردی از شما برای ذخیره‌ی تصویر یافت نشد."));
        }

        byte[] bytes;
        string name;
        if (drawn)
        {
            var value = invocation.Values.GetValueOrDefault(field);
            var bad = Text("The drawing is empty or not valid; draw it again.", "امضا خالی است یا معتبر نیست؛ دوباره امضا کنید.");
            if (string.IsNullOrWhiteSpace(value) || !value.StartsWith(PngPrefix, StringComparison.Ordinal)) return ActionOutcome.Refused(field, bad);
            try { bytes = System.Convert.FromBase64String(value[PngPrefix.Length..]); }
            catch (FormatException) { return ActionOutcome.Refused(field, bad); }
            // SCRUM-202: a drawn image is not a form file, so it is checked here with the same allow-list (PNG bytes)
            if (bytes.Length == 0 || !UploadPolicy.SignatureMatches(".png", bytes.AsSpan(0, Math.Min(bytes.Length, UploadPolicy.HeadLength)))) return ActionOutcome.Refused(field, bad);
            name = "signature.png";
        }
        else
        {
            var file = invocation.Files?.FirstOrDefault(f => f.Field == field);
            if (file is null || file.Length == 0) return ActionOutcome.Refused(field, Text("Choose an image.", "یک تصویر انتخاب کنید."));
            var limitMb = p["maxFileMb"] is JsonValue mv && mv.TryGetValue<int>(out var mb) ? mb : 10;
            if (file.Length > limitMb * 1024L * 1024L) return ActionOutcome.Refused(field, Text($"The image is larger than {limitMb} MB.", $"حجم تصویر بیش از {limitMb} مگابایت است."));
            var check = await guard.CheckAsync(UploadProfile.Image, file.FileName, file.ContentType, file.Length, file.Open, ct);
            if (!check.Ok) return ActionOutcome.Refused(field, Text("This image type is not supported or its content does not match.", "نوع این تصویر پشتیبانی نمی‌شود یا محتوای آن مطابقت ندارد."));
            await using var stream = file.Open();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, ct);
            bytes = copy.ToArray();
            name = check.FileName ?? UploadPolicy.SafeFileName(file.FileName);
        }

        var images = scope.ServiceProvider.GetRequiredService<IProtectedImageStore>();
        using var content = new MemoryStream(bytes);
        var url = await images.SaveAsync(folder, name, content);
        if (row is not null)
        {
            entity!.ClrType.GetProperty(EntityJson.Str(row["property"])!)!.SetValue(target, url);
            await db.SaveChangesAsync(ct);
        }
        return ActionOutcome.Done(returned: new Dictionary<string, string?> { ["url"] = url });
    }

    /// <summary>The row whose owner property is the user's id (tracked, to be written).</summary>
    private static async Task<object?> OwnRowAsync<T>(PEMSDbContext db, string owner, int id, CancellationToken ct) where T : class
    {
        var x = System.Linq.Expressions.Expression.Parameter(typeof(T), "x");
        var member = System.Linq.Expressions.Expression.Property(x, owner);
        var body = System.Linq.Expressions.Expression.Equal(member, System.Linq.Expressions.Expression.Constant(id, member.Type));
        return await db.Set<T>().Where(System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(body, x)).Take(2).SingleOrDefaultAsync(ct);
    }
}

/// <summary>
/// <c>file.export</c>: the rows of a grid data source definition as a CSV, Excel or PDF file (SCRUM-615, SCRUM-800). Parameters: <c>dataSource</c> (key of a grid data source), <c>format</c> (csv, xlsx or pdf), <c>fileName</c> (without extension), <c>title</c> (pdf: the heading, a text in both languages), <c>landscape</c> (pdf, default true),
/// <c>columns</c> (<c>{ "field": "name", "header": {fa, en} }</c>), <c>maxRows</c> (at most 50000; left out: every row of a csv or xlsx, which is written page by page, and 5000 of a pdf). The data source is read with the rights of the user (its permission, the provider's roles, row-level rules); the posted values
/// (search, sort, filters, as in a list) narrow the rows. A cell that would be read as a formula is written as text.
/// SCRUM-1250 (use train 1): a column may name a date <c>format</c> (for example <c>yyyy-MM-dd HH:mm:ss</c>, always Gregorian with Latin digits, in both languages) for a date value; <c>get</c> (true or false, default
/// false) lets a link download the file with <c>GET /a/{key}?f.x=...</c> (a read only export; the permission and the gate are the same as on POST). <c>dateSeparator</c> (<c>-</c> default, or <c>_</c>) is the character between the file name and its date; <c>dateFormat</c> (SCRUM-1385, <c>yyyyMMdd</c> default) is how the date is written, with the time when it is wanted (<c>yyyyMMdd_HHmm</c>).
/// <c>fileNameFrom</c> (<c>{ "dataSource": "key", "field": "name", "suffix": "-x" }</c>) names the file after the record it is about: the first row of that grid source, read with the same posted
/// values and the rights of the user, gives <c>{field}{suffix}.{format}</c> (no date; a character a file name cannot hold becomes <c>_</c>). When that read returns no row the export is refused
/// (a GET answers not found), so a record the user may not read gives no file at all.
/// </summary>
public sealed class FileExportAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    /// <summary>SCRUM-1283: the run reads its data source through the data source executor, so its gate is the executor's decision on that source (forbidden: refused).</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (EntityJson.Str(invocation.Parameters?["dataSource"]) is not { } key) return true;
        using var scope = ActionScope.Open(scopes);
        return await scope.ServiceProvider.GetRequiredService<DataSourceExecutor>().AccessAsync(key, invocation.Culture, invocation.Roles, invocation.UserName, ct: ct) != DataStatus.Forbidden;
    }

    public const string HandlerKey = "file.export";
    public const int DefaultMaxRows = 5000;
    public const int AbsoluteMaxRows = 50000;
    private static readonly Regex Name = new("^[A-Za-z0-9._ -]{1,80}$", RegexOptions.Compiled);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:file.export");
    private static readonly Regex DateFormat = new("^[yMdHhmsft:/. -]{1,40}$", RegexOptions.Compiled);
    private static readonly Regex FieldName = new("^[A-Za-z][A-Za-z0-9_]{0,60}$", RegexOptions.Compiled);
    private static readonly Regex Suffix = new("^[A-Za-z0-9._ -]{0,40}$", RegexOptions.Compiled);

    /// <summary>SCRUM-1250: whether the parameters of a <c>file.export</c> action declare <c>get: true</c> (a link may download it).</summary>
    public static bool IsGet(JsonObject? parameters) => parameters?["get"] is JsonValue v && v.TryGetValue<bool>(out var get) && get;

    /// <summary>The error of a <c>get</c> that is not true or false (<c>file.export</c>, <c>record.import.template</c> and <c>.errors</c> take it).</summary>
    public static void CheckGet(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["get"] is { } get && !(get is JsonValue gv && gv.TryGetValue<bool>(out _))) errors.Add(new("/get", "wrong-type", "Def_Err_Type", "get is true or false."));
    }
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of file.export."));
        if (string.IsNullOrWhiteSpace(EntityJson.Str(parameters?["dataSource"]))) errors.Add(new("/dataSource", "required", "Def_Err_Required", "dataSource is the key of a grid data source definition."));
        if (EntityJson.Str(parameters?["format"]) is not ("csv" or "xlsx" or "pdf")) errors.Add(new("/format", "unknown-format", "Def_Err_Type", "format is csv, xlsx or pdf."));
        if (parameters?["title"] is { } title) DataSourceDefinitionKind.CheckLabel(title, "/title", errors);
        if (parameters?["landscape"] is { } land && !(land is JsonValue lv && lv.TryGetValue<bool>(out _))) errors.Add(new("/landscape", "wrong-type", "Def_Err_Type", "landscape is true or false."));
        CheckGet(parameters, errors);
        if (parameters?["dateFormat"] is { } df && !(EntityJson.Str(df) is { Length: <= 20 } stamp && System.Text.RegularExpressions.Regex.IsMatch(stamp, "^[yMdHms]{2,}([-_][yMdHms]{2,})*$"))) errors.Add(new("/dateFormat", "wrong-type", "Def_Err_Type", "dateFormat is a date format of y, M, d, H, m and s, with - or _ between them, e.g. yyyyMMdd_HHmm."));
        if (parameters?["dateSeparator"] is { } ds && EntityJson.Str(ds) is not ("-" or "_")) errors.Add(new("/dateSeparator", "wrong-type", "Def_Err_Type", "dateSeparator is - (default) or _: the character between the file name and its date."));
        if (parameters?["fileName"] is { } fn && (EntityJson.Str(fn) is not { } name || !Name.IsMatch(name))) errors.Add(new("/fileName", "invalid-name", "Def_Err_Type", "fileName is letters, digits, space . _ - (no extension, no path)."));
        if (parameters?["fileNameFrom"] is { } nameFrom)
        {
            if (nameFrom is not JsonObject fo || string.IsNullOrWhiteSpace(EntityJson.Str(fo["dataSource"])) || EntityJson.Str(fo["field"]) is not { } ff || !FieldName.IsMatch(ff)
                || (fo["suffix"] is { } sx && (EntityJson.Str(sx) is not { } ss || !Suffix.IsMatch(ss))) || fo.Any(x => !CatalogInputs.Of("action:file.export.fileNameFrom").Contains(x.Key)))
                errors.Add(new("/fileNameFrom", "wrong-type", "Def_Err_Type", "fileNameFrom is { dataSource, field, suffix }: a grid data source key, a field name and an optional suffix of letters, digits, space . _ -."));
        }
        if (parameters?["maxRows"] is { } mr && !(mr is JsonValue mv && mv.TryGetValue<int>(out var rows) && rows is >= 1 and <= AbsoluteMaxRows)) errors.Add(new("/maxRows", "range", "Def_Err_Range", $"maxRows is a whole number from 1 to {AbsoluteMaxRows}."));
        if (parameters?["columns"] is not JsonArray columns || columns.Count == 0 || columns.Count > 60) errors.Add(new("/columns", "required", "Def_Err_Required", "columns is a list of 1 to 60 columns."));
        else
            for (var i = 0; i < columns.Count; i++)
            {
                if (columns[i] is not JsonObject c || string.IsNullOrWhiteSpace(EntityJson.Str(c["field"]))) { errors.Add(new($"/columns/{i}/field", "required", "Def_Err_Required", "A column names its field.")); continue; }
                DataSourceDefinitionKind.CheckLabel(c["header"], $"/columns/{i}/header", errors);
                if (c["format"] is { } f && (EntityJson.Str(f) is not { } fs || !DateFormat.IsMatch(fs))) errors.Add(new($"/columns/{i}/format", "wrong-type", "Def_Err_Type", "format is a date format of y M d H h m s f t : / . - and space."));
            }
        return errors;
    }

    private static TranslatableText Text(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>A text that a spreadsheet program would read as a formula gets a leading quote, so an exported cell can never run.</summary>
    public static string Safe(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;

    // SCRUM-228: a date or date-time value of the data source arrives as ISO text ("2026-12-09T00:00:00"); it is written as the grid shows it, never as raw ISO
    private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}(T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})?)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The text of one exported cell in the language of the request. A date (no time, or midnight) is <c>yyyy-MM-dd</c>, and in Persian the Jalali <c>yyyy/MM/dd</c> as the grid shows it;
    /// a date with a time is <c>yyyy-MM-dd HH:mm</c> as the grid's date-time column; the clock time is kept as written (no time-zone shift). Any other value is its text.</summary>
    public static string CellText(JsonNode? value, CultureInfo culture, string? format = null) => value switch
    {
        null => "",
        JsonValue v when v.TryGetValue<string>(out var s) => (format is null ? DateText(s, culture) : FormattedDate(s, format)) ?? s,
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
        _ => value.ToJsonString().Trim('"'),
    };

    /// <summary>SCRUM-1250: an ISO date or date-time in a column's own <paramref name="format"/>, Gregorian with Latin digits in both languages (the request culture of the site keeps
    /// the Gregorian calendar for Persian too, so this is the text the old exports wrote); null when <paramref name="text"/> is not one.</summary>
    public static string? FormattedDate(string text, string format)
        => IsoDate.IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.DateTime.ToString(format, CultureInfo.InvariantCulture) : null;

    /// <summary>SCRUM-1250: a record's value as part of a file name; a character a file name cannot hold becomes <c>_</c> (as a browser saves it).</summary>
    public static string FileNamePart(string value)
        => new(value.Trim().Select(ch => char.IsControl(ch) || ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : ch).ToArray());

    /// <summary>The display text of an ISO date or date-time; null when <paramref name="text"/> is not one.</summary>
    public static string? DateText(string text, CultureInfo culture)
    {
        if (!IsoDate.IsMatch(text) || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)) return null;
        var clock = parsed.DateTime;                                                                         // the date and time as written
        if (clock.TimeOfDay != TimeSpan.Zero) return clock.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return culture.TwoLetterISOLanguageName == "fa" ? PEMS.Application.Common.JalaliDate.Format(clock) : clock.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>A PDF table of the rows (SCRUM-800), drawn by the one PDF engine (SCRUM-839): the grid is turned into a layout (heading, one table, page number) and the rows into a dataset; the page direction follows the language.</summary>
    public static byte[] Pdf(string? title, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows, bool rtl, bool landscape)
    {
        var columns = new JsonArray();
        for (var i = 0; i < headers.Count; i++) columns.Add(new JsonObject { ["header"] = headers[i].Replace("{{", "{ {"), ["field"] = "c" + i });
        var header = new JsonArray();
        if (!string.IsNullOrWhiteSpace(title)) header.Add(new JsonObject { ["type"] = "heading", ["text"] = title.Replace("{{", "{ {"), ["size"] = 13, ["paddingBottom"] = 6 });
        var layout = new JsonObject
        {
            ["page"] = new JsonObject { ["size"] = "A4", ["orientation"] = landscape ? "landscape" : "portrait", ["margin"] = 1, ["fontSize"] = 9, ["contentPadding"] = 0 },
            ["direction"] = rtl ? "rtl" : "ltr",
            ["header"] = header,
            ["body"] = new JsonArray(new JsonObject { ["type"] = "table", ["dataset"] = "rows", ["columns"] = columns }),
            ["footer"] = new JsonArray(new JsonObject { ["type"] = "pageNumber" }),
        };
        var records = new JsonArray();
        foreach (var row in rows)
        {
            var record = new JsonObject();
            for (var i = 0; i < row.Count; i++) record["c" + i] = row[i];
            records.Add(record);
        }
        return PdfLayoutRenderer.Render(layout, new Dictionary<string, JsonArray> { ["rows"] = records }, rtl ? CultureInfo.GetCultureInfo("fa") : CultureInfo.InvariantCulture);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var key = EntityJson.Str(p?["dataSource"]);
        var format = EntityJson.Str(p?["format"]);
        var columns = (p?["columns"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        if (key is null || format is null || columns.Count == 0) return ActionOutcome.Refused(Text("The action is not set up.", "کنش درست تنظیم نشده است."));
        var maxRows = p?["maxRows"] is JsonValue mv && mv.TryGetValue<int>(out var m) ? m : format switch { "pdf" => DefaultMaxRows, "xlsx" => ExportFiles.SheetRows, _ => int.MaxValue };

        using var scope = ActionScope.Open(scopes);
        var data = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
        var culture = CultureInfo.GetCultureInfo(invocation.Culture);
        var narrowing = invocation.Values.Where(v => v.Key is not ("page" or "pageSize")).ToList();

        string? named = null;                                                                                // SCRUM-1250: the file is named after the record it is about
        if (p?["fileNameFrom"] is JsonObject nameFrom && EntityJson.Str(nameFrom["dataSource"]) is { } fromKey && EntityJson.Str(nameFrom["field"]) is { } fromField)
        {
            var head = await data.QueryAsync(fromKey, narrowing.Concat([new KeyValuePair<string, string?>("page", "1"), new KeyValuePair<string, string?>("pageSize", "1")]), invocation.Culture, invocation.Roles, invocation.UserName, ct: ct);
            if (head.Status != DataStatus.Ok || head.Items is not { Count: > 0 } found) return ActionOutcome.Refused(Text("The record no longer exists.", "رکورد دیگر وجود ندارد."));
            var value = (JsonSerializer.SerializeToNode(found[0], Web) as JsonObject)?[fromField] switch { JsonValue v when v.TryGetValue<string>(out var s) => s, null => null, var n => n.ToJsonString().Trim('"') };
            if (!string.IsNullOrWhiteSpace(value)) named = FileNamePart(value) + (EntityJson.Str(nameFrom["suffix"]) ?? "");
        }

        if (scope.ServiceProvider.GetService<HiddenFields>() is { } unreadable && await unreadable.OfAsync(key, invocation.Roles, ct) is { Count: > 0 } hidden)   // SCRUM-1268
            columns.RemoveAll(c => EntityJson.Str(c["field"]) is { } field && hidden.Contains(field));
        if (columns.Count == 0) return ActionOutcome.Refused(Text("You may not read any column of this export.", "اجازه خواندن هیچ ستونی از این خروجی را ندارید."));
        var headers = columns.Select(c => c["header"]?.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(culture) ?? EntityJson.Str(c["field"])!).ToList();
        ActionOutcome? refused = null;
        var pages = PagesAsync(data, key, invocation, narrowing, columns, culture, maxRows, no => refused = no, ct);
        Stream content;
        if (format == "pdf")   // the pages of a PDF are laid out together, so its rows are held (maxRows)
        {
            var rows = new List<IReadOnlyList<string>>();
            await foreach (var page in pages) rows.AddRange(page);
            var landscape = p?["landscape"] is not JsonValue lv || !lv.TryGetValue<bool>(out var l) || l;
            content = new MemoryStream(refused is null ? Pdf(p?["title"]?.Deserialize<TranslatableText>(PemsJson.Options)?.Resolve(culture), headers, rows, culture.TextInfo.IsRightToLeft, landscape) : []);
        }
        else
        {
            content = ExportFiles.Temporary();
            try { await (format == "csv" ? ExportFiles.CsvAsync(content, headers, pages) : ExportFiles.XlsxAsync(content, headers, pages, culture.TextInfo.IsRightToLeft)); }
            catch { await content.DisposeAsync(); throw; }
        }
        if (refused is not null) { await content.DisposeAsync(); return refused; }
        content.Position = 0;
        var baseName = EntityJson.Str(p?["fileName"]) ?? "export";
        var fileName = named is not null ? $"{named}.{format}" : $"{baseName}{EntityJson.Str(p?["dateSeparator"]) ?? "-"}{DateTime.Now.ToString(EntityJson.Str(p?["dateFormat"]) ?? "yyyyMMdd", CultureInfo.InvariantCulture)}.{format}";
        var contentType = format switch { "csv" => "text/csv; charset=utf-8", "pdf" => "application/pdf", _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" };
        return ActionOutcome.Download(new FileResult(content, fileName, contentType));
    }

    /// <summary>The cells of the rows, a page of the data source at a time; when the source is refused, or holds more rows than <paramref name="maxRows"/>, <paramref name="refuse"/> is told and there are no more pages.</summary>
    private static async IAsyncEnumerable<List<IReadOnlyList<string>>> PagesAsync(DataSourceExecutor data, string key, ActionInvocation invocation, List<KeyValuePair<string, string?>> narrowing, List<JsonObject> columns,
        CultureInfo culture, int maxRows, Action<ActionOutcome> refuse, [EnumeratorCancellation] CancellationToken ct)
    {
        const int size = PEMS.Application.Grids.GridRequest.MaxPageSize;
        static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
        for (var page = 1; ; page++)
        {
            var query = narrowing.Concat([new KeyValuePair<string, string?>("page", page.ToString(CultureInfo.InvariantCulture)), new KeyValuePair<string, string?>("pageSize", size.ToString(CultureInfo.InvariantCulture))]);
            var result = await data.QueryAsync(key, query, invocation.Culture, invocation.Roles, invocation.UserName, ct: ct);
            var refused = result.Status switch
            {
                DataStatus.NotFound => Text("The data is not set up.", "منبع داده درست تنظیم نشده است."),
                DataStatus.Forbidden => Text("You may not do this.", "اجازه‌ی انجام این کار را ندارید."),
                DataStatus.Invalid => TranslatableText.Literal(result.Error ?? "The request is not valid."),
                // SCRUM-1250 (wave 2d): a filter that matches more rows than maxRows is refused, never cut silently (the message the exports had before)
                _ when result.Total > maxRows => TranslatableText.Of(("en", $"Export limited to {Number(maxRows)} rows; the current filter matches {Number(result.Total)}. Narrow the filter and try again."),
                    ("fa", $"خروجی حداکثر {Number(maxRows)} ردیف است؛ فیلتر فعلی {Number(result.Total)} ردیف را شامل می‌شود. فیلتر را محدودتر کنید و دوباره تلاش کنید.")),
                _ => null,
            };
            if (refused is not null) { refuse(ActionOutcome.Refused(refused)); yield break; }
            var items = result.Items ?? [];
            yield return items.Select(item =>
            {
                var node = JsonSerializer.SerializeToNode(item, Web) as JsonObject ?? [];
                return (IReadOnlyList<string>)columns.Select(c => CellText(node[EntityJson.Str(c["field"])!], culture, EntityJson.Str(c["format"]))).ToList();
            }).ToList();
            if (items.Count < size || page * size >= result.Total) yield break;
        }
    }
}

/// <summary>
/// <c>file.download</c>: a stored file for the user to download, by the key the upload gave (SCRUM-615). Parameters: <c>field</c> (the posted value that holds the key, default <c>key</c>), <c>prefix</c> (the logical folder the key must
/// be in, for example <c>docs/comments</c>: a key outside it is refused, so a definition can only serve the files of the folder it names), <c>fileName</c> (optional name shown to the user; default the stored name), <c>maxMb</c> (default 50).
/// The action's own permission and roles decide who may run it. <c>authorizeBy</c> (SCRUM-801) is the record-level decision: <c>{ "dataSource": "key", "filter": "fileKey" }</c> reads the grid data source of the owning record, filtered by the file key (<c>f.fileKey=eq:key</c>),
/// with the rights of the user (its permission and row-level rules); the file is served only when that read returns a record, so a user who may not read the record that owns the file gets nothing.
/// SCRUM-1296: <c>inline</c> (true or false, default false) marks the produced file as one that may be shown in the page; only such an action runs on the GET route <c>GET /a/{key}</c>
/// (<see cref="PEMS.Web.Controllers.ActionHostController.Show"/>). The POST hosts ignore the mark, so <c>POST /a/{key}</c> stays an attachment.
/// </summary>
public sealed class FileDownloadAction(IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "file.download";
    public const int DefaultMaxMb = 50;
    private static readonly Regex Prefix = new("^[a-z0-9][a-z0-9/_-]{0,60}$", RegexOptions.Compiled);
    private static readonly Regex FieldName = new("^[A-Za-z][A-Za-z0-9_.-]{0,60}$", RegexOptions.Compiled);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:file.download");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>A key is served only inside the folder the definition names: it starts with <c>prefix/</c> and has no way out of it.</summary>
    public static bool KeyAllowed(string prefix, string? key)
        => !string.IsNullOrWhiteSpace(key) && key.StartsWith(prefix + "/", StringComparison.Ordinal) && !key.Contains("..", StringComparison.Ordinal)
           && !key.Contains('\\') && !key.Contains(':') && !key.StartsWith('/');

    /// <summary>SCRUM-1296: whether the parameters of a <c>file.download</c> action declare <c>inline: true</c>.</summary>
    public static bool IsInline(JsonObject? parameters) => parameters?["inline"] is JsonValue v && v.TryGetValue<bool>(out var inline) && inline;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of file.download."));
        if (parameters is not null && parameters.ContainsKey("inline") && !(parameters["inline"] is JsonValue iv && iv.TryGetValue<bool>(out _))) errors.Add(new("/inline", "wrong-type", "Def_Err_Type", "inline is true or false."));
        if (parameters?["field"] is { } f && !(EntityJson.Str(f) is { } fs && FieldName.IsMatch(fs))) errors.Add(new("/field", "invalid-field", "Def_Err_Type", "field is the name of the posted value that holds the file key."));
        if (EntityJson.Str(parameters?["prefix"]) is not { } prefix || !Prefix.IsMatch(prefix) || prefix.Contains("//", StringComparison.Ordinal)) errors.Add(new("/prefix", "required", "Def_Err_Required", "prefix is the logical folder the files are in (lower-case letters, digits, / _ -)."));
        if (parameters?["fileName"] is { } n && !(EntityJson.Str(n) is { } ns && ns.Length is >= 1 and <= 120)) errors.Add(new("/fileName", "invalid-name", "Def_Err_Type", "fileName is a name of 1 to 120 characters."));
        if (parameters?["maxMb"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var mb) && mb is >= 1 and <= 500)) errors.Add(new("/maxMb", "range", "Def_Err_Range", "maxMb is a whole number from 1 to 500."));
        if (parameters?["authorizeBy"] is { } by)
        {
            if (by is not JsonObject auth) errors.Add(new("/authorizeBy", "wrong-type", "Def_Err_Type", "authorizeBy is { dataSource, filter }."));
            else
            {
                foreach (var a in auth) if (!CatalogInputs.Of("action:file.download.authorizeBy").Contains(a.Key)) errors.Add(new("/authorizeBy/" + a.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{a.Key}' is not a property of authorizeBy."));
                if (string.IsNullOrWhiteSpace(EntityJson.Str(auth["dataSource"]))) errors.Add(new("/authorizeBy/dataSource", "required", "Def_Err_Required", "dataSource is the key of the grid data source of the record that owns the file."));
                if (EntityJson.Str(auth["filter"]) is not { } filter || !FieldName.IsMatch(filter)) errors.Add(new("/authorizeBy/filter", "required", "Def_Err_Required", "filter is the field of the data source that holds the file key."));
            }
        }
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (EntityJson.Str(p?["prefix"]) is not { } prefix) return ActionOutcome.Refused(Text("The action is not set up.", "کنش درست تنظیم نشده است."));
        var field = EntityJson.Str(p?["field"]) ?? "key";
        var key = invocation.Values.GetValueOrDefault(field);
        if (!KeyAllowed(prefix, key)) return ActionOutcome.Refused(field, Text("This file cannot be downloaded here.", "این فایل از اینجا قابل دریافت نیست."));

        using var scope = ActionScope.Open(scopes);
        if (p?["authorizeBy"] is JsonObject authorize)
        {
            var data = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
            var query = new List<KeyValuePair<string, string?>>
            {
                new("f." + EntityJson.Str(authorize["filter"]), "eq:" + key), new("page", "1"), new("pageSize", "1"),
            };
            var owner = await data.QueryAsync(EntityJson.Str(authorize["dataSource"])!, query, invocation.Culture, invocation.Roles, invocation.UserName, ct: ct);
            if (owner.Status != DataStatus.Ok || (owner.Items?.Count ?? 0) == 0)      // not found, not allowed or no record of this user's view owns the file: the same answer, so nothing is revealed
                return ActionOutcome.Refused(field, Text("This file cannot be downloaded here.", "این فایل از اینجا قابل دریافت نیست."));
        }
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
        if (!await storage.ExistsAsync(key!)) return ActionOutcome.Refused(field, Text("The file was not found.", "فایل پیدا نشد."));

        var limit = (p?["maxMb"] is JsonValue mv && mv.TryGetValue<int>(out var mb) ? mb : DefaultMaxMb) * 1024L * 1024L;
        await using var stream = await storage.OpenReadAsync(key!);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        if (buffer.Length > limit) return ActionOutcome.Refused(field, Text("The file is too large to download here.", "حجم فایل برای دریافت از اینجا بیش از حد است."));

        var name = UploadPolicy.SafeFileName(EntityJson.Str(p?["fileName"]) ?? invocation.Values.GetValueOrDefault("fileName") ?? Path.GetFileName(key!));
        return ActionOutcome.Download(new FileResult(buffer.ToArray(), name, UploadPolicy.ContentTypeFor(name), IsInline(p)));
    }

    private static TranslatableText Text(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
}

/// <summary>
/// SCRUM-1250 (wave 2d): <c>file.ftp</c>, sends one uploaded file to the FTP server the platform is configured with (<c>IFtpUploadService</c>, the <c>Ftp</c> settings) and returns <c>remotePath</c>
/// and <c>fileName</c>, so a following step of <c>action.steps</c> can keep the path on a record. Parameters: <c>field</c> (the form field of the file), <c>profile</c> (default attachment) and
/// <c>maxFileMb</c> (as file.upload: the same upload checks run first), <c>required</c>, <c>failed</c> (the fa/en refusal when the server is not set up or refuses; the file is not kept in PEMS).
/// The remote folder is the step value <c>folder</c> (a step before it makes it, for example a record.number into a folder field). No file and not required: nothing is sent, <c>remotePath</c> is empty.
/// </summary>
public sealed class FtpUploadAction(IUploadGuard guard, IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "file.ftp";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:file.ftp");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var p in parameters ?? []) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a setting of file.ftp."));
        if (EntityJson.Str(parameters?["field"]) is not { Length: > 0 }) errors.Add(new("/field", "required", "Def_Err_Required", "field is the form field the file comes in."));
        if (parameters?["profile"] is { } profile && (EntityJson.Str(profile) is not { } name || !FileUploadAction.ProfileNames.Contains(name, StringComparer.Ordinal))) errors.Add(new("/profile", "unknown-profile", "Def_Err_Type", $"profile is one of: {string.Join(", ", FileUploadAction.ProfileNames)}."));
        if (parameters?["maxFileMb"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var mb) && mb is >= 1 and <= 500)) errors.Add(new("/maxFileMb", "range", "Def_Err_Range", "maxFileMb is a whole number from 1 to 500."));
        if (parameters?["required"] is { } req && !(req is JsonValue rv && rv.TryGetValue<bool>(out _))) errors.Add(new("/required", "wrong-type", "Def_Err_Type", "required is true or false."));
        if (parameters?["failed"] is { } failed) DataSourceDefinitionKind.CheckLabel(failed, "/failed", errors);
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var field = EntityJson.Str(p?["field"]);
        if (field is null) return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        var file = invocation.Files?.FirstOrDefault(f => f.Field == field);
        var required = p?["required"] is JsonValue rv && rv.TryGetValue<bool>(out var r) && r;
        if (file is null)
            return required ? ActionOutcome.Refused(field, TranslatableText.Of(("en", "Choose a file."), ("fa", "یک فایل انتخاب کنید."))) : ActionOutcome.Done(returned: new Dictionary<string, string?> { ["remotePath"] = "", ["fileName"] = "" });

        var limitMb = p?["maxFileMb"] is JsonValue mv && mv.TryGetValue<int>(out var mb) ? mb : 0;
        if (limitMb > 0 && file.Length > limitMb * 1024L * 1024L) return ActionOutcome.Refused(field, FileUploadAction.Reason(UploadErrors.TooLarge, file.FileName, limitMb));
        var profile = Enum.TryParse<UploadProfile>(EntityJson.Str(p?["profile"]) ?? "attachment", ignoreCase: true, out var chosen) ? chosen : UploadProfile.Attachment;
        var check = await guard.CheckAsync(profile, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok) return ActionOutcome.Refused(field, FileUploadAction.Reason(check.Error ?? "", check.FileName ?? file.FileName, limitMb));

        var name = check.FileName ?? UploadPolicy.SafeFileName(file.FileName);
        var folder = invocation.Values.GetValueOrDefault("folder") ?? "";
        try
        {
            using var scope = ActionScope.Open(scopes);
            await using var stream = file.Open();
            var remotePath = await scope.ServiceProvider.GetRequiredService<IFtpUploadService>().UploadAsync(stream, name, folder);
            return ActionOutcome.Done(returned: new Dictionary<string, string?> { ["remotePath"] = remotePath, ["fileName"] = name });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var failed = p?["failed"] as JsonObject;
            return ActionOutcome.Refused(TranslatableText.Of(("en", EntityJson.Str(failed?["en"]) ?? "The upload to the FTP server failed."), ("fa", EntityJson.Str(failed?["fa"]) ?? "آپلود روی FTP ناموفق بود.")));
        }
    }
}
