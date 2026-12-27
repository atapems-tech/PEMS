using System.Globalization;
using System.Reflection;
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
    public FileResult(byte[] bytes, string fileName, string contentType, bool inline = false)
        : this(new MemoryStream(bytes, writable: false), fileName, contentType, inline) { }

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
public sealed class FileUploadAction(IUploadGuard guard, IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler
{
    public const string HandlerKey = "file.upload";
    private static readonly Regex Folder = new("^[a-z0-9][a-z0-9/_-]{0,60}$", RegexOptions.Compiled);
    internal static readonly Regex FieldName = new("^[A-Za-z][A-Za-z0-9_.-]{0,60}$", RegexOptions.Compiled);

    private static readonly IReadOnlyDictionary<string, UploadProfile> Profiles = new Dictionary<string, UploadProfile>(StringComparer.Ordinal)
    {
        ["attachment"] = UploadProfile.Attachment,
        ["image"] = UploadProfile.Image,
        ["spreadsheet"] = UploadProfile.Spreadsheet,
        ["csv"] = UploadProfile.Csv,
        ["pdf"] = UploadProfile.Pdf,
    };

    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:file.upload");

    /// <summary>SCRUM-1296: the upload profiles a definition may name (a model file field's <c>profile</c> is checked against the same list).</summary>
    public static IReadOnlyCollection<string> ProfileNames => [.. Profiles.Keys];

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(parameters, Allowed, "", "a setting of file.upload");
        if (Str(parameters?["field"]) is not { } field || !FieldName.IsMatch(field))
            errors.Required("/field", "field is the form field the file comes in.");
        if (Str(parameters?["profile"]) is not { } profile || !Profiles.ContainsKey(profile))
            errors.Add(new("/profile", "unknown-profile", "Def_Err_Type", $"profile is one of: {string.Join(", ", Profiles.Keys)}."));
        if (Str(parameters?["folder"]) is not { } folder || !Folder.IsMatch(folder))
            errors.Add(new("/folder", "invalid-folder", "Def_Err_Type", "folder is a logical folder of lower-case letters, digits, / _ - (for example shop/comments)."));
        errors.ExpectRange(parameters?["maxFileMb"], 1, 500, "/maxFileMb", "maxFileMb is a whole number from 1 to 500.");
        errors.Expect(parameters?["required"], IsYesNo, "/required", "required is true or false.");
    }

    internal static TranslatableText Reason(string error, string fileName, int maxMb) => error switch
    {
        UploadErrors.Empty => Msg("The file is empty.", "فایل خالی است."),
        UploadErrors.TypeNotAllowed => Msg($"File {fileName}: this file type is not allowed here.", $"فایل {fileName}: این نوع فایل در اینجا مجاز نیست."),
        UploadErrors.TooLarge => Msg($"File {fileName} is larger than {maxMb} MB.", $"حجم فایل {fileName} بیش از {maxMb} مگابایت است."),
        UploadErrors.ContentMismatch => Msg($"File {fileName}: the content does not match its type.", $"فایل {fileName}: محتوا با نوع فایل مطابقت ندارد."),
        UploadErrors.Infected => Msg($"File {fileName} was refused by the virus scan.", $"فایل {fileName} توسط ضدویروس رد شد."),
        _ => Msg($"File {fileName} could not be checked and was refused.", $"فایل {fileName} بررسی نشد و رد شد."),
    };

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var field = Str(p?["field"]);
        if (field is null || !Profiles.TryGetValue(Str(p?["profile"]) ?? "", out var profile) || Str(p?["folder"]) is not { } folder)
            return ActionOutcome.NotSetUp;

        var none = new Dictionary<string, string?> { ["key"] = "", ["fileName"] = "", ["size"] = "0", ["contentType"] = "", ["extension"] = "" };
        var (file, name, answer) = await TakeAsync(guard, invocation, field, profile, none, ct);
        if (file is null) return answer!;

        using var scope = ActionScope.Open(scopes);
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
        string hash;
        // SCRUM-1069: the SHA-256 of the content, for a row that keeps it
        await using (var content = file.Open()) hash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(content, ct));
        await using var stream = file.Open();
        var key = await storage.SaveAsync(folder, name, stream);
        return ActionOutcome.Done(returned: new Dictionary<string, string?>
        {
            ["key"] = key,
            ["fileName"] = name,
            ["size"] = file.Length.ToString(CultureInfo.InvariantCulture),
            ["contentType"] = UploadPolicy.ContentTypeFor(name),
            ["extension"] = Path.GetExtension(name),
            ["hash"] = hash,
        });
    }

    /// <summary>
    /// The posted file of <paramref name="field"/> with its safe name, after the checks every upload action has: chosen when it is required, not over <c>maxFileMb</c>, its content allowed by
    /// the profile. Without a file to store the answer of the action; <paramref name="none"/> is what it returns when no file was chosen and none is required.
    /// </summary>
    internal static async Task<(UploadedFile? File, string Name, ActionOutcome? Answer)> TakeAsync(IUploadGuard guard, ActionInvocation invocation, string field, UploadProfile profile,
        Dictionary<string, string?> none, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (invocation.Files?.FirstOrDefault(f => f.Field == field) is not { } file)
            return (null, "", On(p?["required"]) ? ActionOutcome.Refused(field, Msg("Choose a file.", "یک فایل انتخاب کنید.")) : ActionOutcome.Done(returned: none));
        var limitMb = WholeNumber(p?["maxFileMb"]) ?? 0;
        if (limitMb > 0 && file.Length > limitMb * 1024L * 1024L)
            return (null, "", ActionOutcome.Refused(field, Reason(UploadErrors.TooLarge, file.FileName, limitMb)));
        var check = await guard.CheckAsync(profile, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok) return (null, "", ActionOutcome.Refused(field, Reason(check.Error ?? "", check.FileName ?? file.FileName, limitMb)));
        return (file, check.FileName ?? UploadPolicy.SafeFileName(file.FileName), null);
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
public sealed class ImageSaveAction(IUploadGuard guard, IServiceScopeFactory scopes, EntityCatalog catalog) : DefinitionHandler(HandlerKey), IActionHandler
{
    public const string HandlerKey = "image.save";
    private const string PngPrefix = "data:image/png;base64,";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:image.save");
    private static readonly HashSet<string> Folders = new(StringComparer.Ordinal) { ProtectedImageStore.ProfilePhotos, ProtectedImageStore.Signatures, ProtectedImageStore.LetterImages };

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(parameters, Allowed, "", "a setting of image.save");
        if (Str(parameters?["field"]) is not { } field || !FileUploadAction.FieldName.IsMatch(field))
            errors.Required("/field", "field is the form field the image comes in.");
        if (parameters?["source"] is { } source && Str(source) is not ("file" or "drawn")) errors.WrongType("/source", "source is file or drawn.");
        if (Str(parameters?["folder"]) is not { } folder || !Folders.Contains(folder))
            errors.Add(new("/folder", "invalid-folder", "Def_Err_Type", $"folder is one of: {string.Join(", ", Folders)}."));
        errors.ExpectRange(parameters?["maxFileMb"], 1, 50, "/maxFileMb", "maxFileMb is a whole number from 1 to 50.");
        if (parameters?["noRow"] is { } noRow) DataSourceDefinitionKind.CheckLabel(noRow, "/noRow", errors);
        if (parameters?["inline"] is { } inline)   // SCRUM-1080: a picture inside a text belongs to no row: it is only stored and its address is given
        {
            if (!On(inline) || parameters["row"] is not null || parameters["noRow"] is not null)
                errors.Overlap("/inline", "inline is true, on a step without row and noRow: the picture is stored and its address returned.");
            return;
        }
        if (parameters?["row"] is not JsonObject row) { errors.Required("/row", "row is { entity, property, owner, user }: the user's own row and the property the URL is written to."); return; }
        var entity = catalog.Get(Str(row["entity"]));
        if (entity is null) { errors.Add(new("/row/entity", "unknown-entity", "Def_Err_UnknownEntity", "The entity is not registered.")); return; }
        var owner = Str(row["owner"]);
        var ownerType = owner is null ? null : entity.ClrType.GetProperty(owner)?.PropertyType;
        if (ownerType is null || (Nullable.GetUnderlyingType(ownerType) ?? ownerType) != typeof(int))
            errors.UnknownField("/row/owner", $"owner is a whole-number property of {entity.Name} holding the user's id.");
        if (row["user"] is { } user && Str(user) is not ("employee" or "user")) errors.WrongType("/row/user", "user is employee or user.");
        var property = Str(row["property"]);
        var target = property is null || property == entity.KeyProperty || property == owner ? null : entity.ClrType.GetProperty(property);
        if (target?.SetMethod is null || target.PropertyType != typeof(string) || target.IsSecret())
            errors.UnknownField("/row/property", $"property is a text property of {entity.Name}, not its key or owner.");
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (ValidateParameters(p).Count > 0) return ActionOutcome.NotSetUp;
        var field = Str(p!["field"])!;
        var folder = Str(p["folder"])!;
        var row = p["row"] as JsonObject;
        var entity = row is null ? null : catalog.Get(Str(row["entity"]))!;
        var drawn = Str(p["source"]) == "drawn";

        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        object? target = null;
        if (row is not null)
        {
            target = await OwnRowAsync(db, entity!.ClrType, row, invocation.UserName, ct);
            if (target is null)
                return ActionOutcome.Refused(p["noRow"]?.Deserialize<TranslatableText>(PemsJson.Options)
                    ?? Msg("No record of yours was found to save the image on.", "رکوردی از شما برای ذخیره‌ی تصویر یافت نشد."));
        }

        var (bytes, name, refused) = drawn ? Drawn(invocation, field) : await UploadedAsync(p, invocation, field, ct);
        if (refused is not null) return refused;
        var images = scope.ServiceProvider.GetRequiredService<IProtectedImageStore>();
        using var content = new MemoryStream(bytes);
        var url = await images.SaveAsync(folder, name, content);
        if (row is not null)
        {
            entity!.ClrType.GetProperty(Str(row["property"])!)!.SetValue(target, url);
            await db.SaveChangesAsync(ct);
        }
        return ActionOutcome.Done(returned: new Dictionary<string, string?> { ["url"] = url });
    }

    /// <summary>The bytes of the drawing the form sent as a PNG data URL.</summary>
    private static (byte[] Bytes, string Name, ActionOutcome? Refused) Drawn(ActionInvocation invocation, string field)
    {
        var value = invocation.Values.GetValueOrDefault(field);
        var bad = ActionOutcome.Refused(field, Msg("The drawing is empty or not valid; draw it again.", "امضا خالی است یا معتبر نیست؛ دوباره امضا کنید."));
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith(PngPrefix, StringComparison.Ordinal)) return ([], "", bad);
        byte[] bytes;
        try { bytes = System.Convert.FromBase64String(value[PngPrefix.Length..]); }
        catch (FormatException) { return ([], "", bad); }
        // a drawn image is not a form file, so it is checked here with the same allow-list (PNG bytes)
        if (bytes.Length == 0 || !UploadPolicy.SignatureMatches(".png", bytes.AsSpan(0, Math.Min(bytes.Length, UploadPolicy.HeadLength)))) return ([], "", bad);
        return (bytes, "signature.png", null);
    }

    /// <summary>The bytes of the image file the form sent, within its size and past the upload guard.</summary>
    private async Task<(byte[] Bytes, string Name, ActionOutcome? Refused)> UploadedAsync(JsonObject p, ActionInvocation invocation, string field,
        CancellationToken ct)
    {
        (byte[], string, ActionOutcome?) No(string en, string fa) => ([], "", ActionOutcome.Refused(field, Msg(en, fa)));
        var file = invocation.Files?.FirstOrDefault(f => f.Field == field);
        if (file is null || file.Length == 0) return No("Choose an image.", "یک تصویر انتخاب کنید.");
        var limitMb = WholeNumber(p["maxFileMb"]) ?? 10;
        if (file.Length > limitMb * 1024L * 1024L) return No($"The image is larger than {limitMb} MB.", $"حجم تصویر بیش از {limitMb} مگابایت است.");
        var check = await guard.CheckAsync(UploadProfile.Image, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok)
            return No("This image type is not supported or its content does not match.", "نوع این تصویر پشتیبانی نمی‌شود یا محتوای آن مطابقت ندارد.");
        await using var stream = file.Open();
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct);
        return (copy.ToArray(), check.FileName ?? UploadPolicy.SafeFileName(file.FileName), null);
    }

    /// <summary>The row of the signed-in user that <c>row</c> describes; null when the user has none.</summary>
    private static async Task<object?> OwnRowAsync(PEMSDbContext db, Type entity, JsonObject row, string? userName, CancellationToken ct)
    {
        var user = await EntityUser.OfAsync(db, userName, ct);
        if ((Str(row["user"]) == "user" ? user.UserId : user.EmployeeId) is not { } id) return null;
        var ownedBy = typeof(ImageSaveAction).GetMethod(nameof(OwnedByAsync), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(entity);
        return await (Task<object?>)ownedBy.Invoke(null, [db, Str(row["owner"])!, id, ct])!;
    }

    /// <summary>The row whose owner property is the user's id (tracked, to be written).</summary>
    private static async Task<object?> OwnedByAsync<T>(PEMSDbContext db, string owner, int id, CancellationToken ct) where T : class
    {
        var x = System.Linq.Expressions.Expression.Parameter(typeof(T), "x");
        var member = System.Linq.Expressions.Expression.Property(x, owner);
        var body = System.Linq.Expressions.Expression.Equal(member, System.Linq.Expressions.Expression.Constant(id, member.Type));
        return await db.Set<T>().Where(System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(body, x)).Take(2).SingleOrDefaultAsync(ct);
    }
}
