using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1298 (E2 IB7a): rich text on a model field.
//   { "slug": "body", "type": "text", "multiline": true, "format": "html", "images": true }
// A field with format html holds the HTML of the editor (Quill, pems-rte.js). The posted value is untrusted: on every record write it is cleaned by
// IRichTextSanitizerService (RichTextSanitizerService, the sanitizer of forms and letters, reused as it is: tag, attribute and css allow-lists, http/https/
// mailto and relative addresses only, only the ql-* editor classes, noopener on links that open a new window). An editor with no text and no picture
// ("<p><br></p>") is stored as empty, so a required check sees it as missing: the rule of FormValueSanitizer. A relative /Files/Image/... address (the GET
// address of an editor image, as letters embed it) stays. Every other field is stored exactly as posted. The grid shows the plain text of the value.
// RecordWrites calls Clean and ModelDefaults.Grid calls PlainText through the binding PR (A13). SCRUM-1294 (IB7b): the editor.image handler below stores
// a picture of the editor as a letter picture is stored, and is registered in EngineRegistrations.Components.cs.

/// <summary>The rich-text step of a model record write: sanitize a <c>format: html</c> field, apply the empty-editor rule, and give its plain text.</summary>
public static class RecordHtml
{
    /// <summary>The value of a field's <c>format</c> that marks it as rich text.</summary>
    public const string Format = "html";

    /// <summary>True when a field's <c>format</c> is <c>html</c>.</summary>
    public static bool IsHtml(string? format) => string.Equals(format, Format, StringComparison.OrdinalIgnoreCase);

    /// <summary>The value to store for a field with the given <c>format</c>: cleaned rich text for <c>html</c>, else the value as posted.</summary>
    public static string? Clean(IRichTextSanitizerService sanitizer, string? format, string? value)
        => IsHtml(format) ? Clean(sanitizer, value) : value;

    /// <summary>The sanitized HTML to store; empty when the editor holds no text and no picture.</summary>
    public static string Clean(IRichTextSanitizerService sanitizer, string? html)
    {
        ArgumentNullException.ThrowIfNull(sanitizer);
        var clean = sanitizer.Sanitize(html);
        if (clean.Length == 0) return clean;
        // "<p><br></p>" is what an empty editor posts
        var hasText = sanitizer.ToPlainText(clean).Length > 0;
        return hasText || clean.Contains("<img", StringComparison.OrdinalIgnoreCase) ? clean : string.Empty;
    }

    /// <summary>Cleans, in place, the posted string value of each of <paramref name="htmlFields"/> that <paramref name="row"/> carries; every other value is left as posted.</summary>
    public static void Clean(IRichTextSanitizerService sanitizer, IEnumerable<string> htmlFields, IDictionary<string, object?> row)
    {
        ArgumentNullException.ThrowIfNull(sanitizer);
        ArgumentNullException.ThrowIfNull(htmlFields);
        ArgumentNullException.ThrowIfNull(row);
        foreach (var field in htmlFields)
        {
            if (!row.TryGetValue(field, out var value)) continue;
            if (value is null or string) row[field] = Clean(sanitizer, (string?)value);
        }
    }

    /// <summary>True when the value, once cleaned, is empty (what a required check reads).</summary>
    public static bool IsEmpty(IRichTextSanitizerService sanitizer, string? html) => Clean(sanitizer, html).Length == 0;

    /// <summary>The plain text of a stored or posted value (the grid column, exports): cleaned first, then the tags removed and the lines kept.</summary>
    public static string PlainText(IRichTextSanitizerService sanitizer, string? html)
    {
        ArgumentNullException.ThrowIfNull(sanitizer);
        return sanitizer.ToPlainText(sanitizer.Sanitize(html));
    }
}

/// <summary>
/// SCRUM-1294 (E2 IB7b): <c>editor.image</c>, the picture button of a rich-text field with <c>images: true</c> (the derived <c>m.x.image</c>,
/// <c>{ "upload": { "profile": "image", "maxFileMb": 10 } }</c>). The posted picture (form field <c>file</c>, as pems-rte.js posts it) is checked by
/// <see cref="IUploadGuard"/> with the image profile and the size limit, stored by <see cref="IProtectedImageStore"/> in the editor-picture folder of letters
/// (<see cref="ProtectedImageStore.LetterImages"/>), and its signed-in GET address (<c>/Files/Image/letter-images/...</c>) is returned as <c>result</c>,
/// which <c>/a/{key}</c> passes on and the editor embeds: what <c>LetterCompose.EditorImage</c> does. No record is read or written; the definition's
/// permission gates the run, and with <c>recordType</c> the user must also hold the model's create or edit permission (SCRUM-1302 G-CE: a creator adds pictures while creating).
/// </summary>
public sealed class EditorImageAction(IUploadGuard guard, IProtectedImageStore images, IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "editor.image";

    /// <summary>The form field the editor posts the picture in.</summary>
    public const string Field = "file";

    /// <summary>The size limit when the definition names none, and the largest it may name (the letter editor's 10 MB).</summary>
    public const int MaxFileMb = 10;

    /// <summary>
    /// The derived action <c>m.x.image</c> of a model with a rich-text field with <c>images: true</c> (the field's <c>uploadUrl</c> is <c>/a/m.x.image</c>): this handler with the image
    /// profile and the letter editor's 10 MB, for who may create or change a record (only they add a picture to one). A model with one write right: gated by <c>m.x.write</c>. With split
    /// rights (SCRUM-1302 G-CE, the pattern of the shared save): gated by <c>m.x.read</c>, and the run refuses a user who holds neither <c>m.x.create</c> nor <c>m.x.edit</c>.
    /// </summary>
    public static JsonObject Definition(ModelInfo model) => Definition(model.Module, model.Slug, model.Rights);

    /// <summary>The derived <c>m.x.image</c> of the model <c>module.model</c> with the verbs it gives their own permission (<see cref="ModelRights"/>; none: <c>m.x.write</c>).</summary>
    public static JsonObject Definition(string module, string model, IReadOnlyList<string>? rights = null) => new()
    {
        ["kind"] = "handler",
        ["handler"] = HandlerKey,
        ["permission"] = ModelRights.Shared(module, model, rights ?? []),
        ["parameters"] = new JsonObject { ["recordType"] = Slug.Address(module, model), ["upload"] = new JsonObject { ["profile"] = "image", ["maxFileMb"] = MaxFileMb } },
        ["success"] = new JsonObject { ["en"] = "The picture was stored.", ["fa"] = "تصویر ذخیره شد." },
    };

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static TranslatableText Text(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>No picture was posted (the words of <c>LetterCompose.EditorImage</c>).</summary>
    public static readonly TranslatableText NoPicture = Text("Choose a picture.", "یک تصویر انتخاب کنید.");

    /// <summary>The posted file is not a picture the editor can show (or its content does not match its type, or the scan refused it).</summary>
    public static readonly TranslatableText NotAPicture = Text("This file is not a picture that can be shown in the text.", "این فایل تصویری نیست که در متن نشان داده شود.");

    /// <summary>The user holds neither the create nor the edit permission of the model.</summary>
    public static readonly TranslatableText NotAllowed = Text("You may not add pictures to this record.", "اجازه‌ی افزودن تصویر به این رکورد را ندارید.");

    /// <summary>The posted picture is larger than the limit.</summary>
    public static TranslatableText TooLarge(int mb) => Text($"The picture is larger than {mb} MB.", $"حجم تصویر بیش از {mb} مگابایت است.");

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        foreach (var (name, _) in parameters ?? [])
            if (name is not ("upload" or "recordType")) errors.Add(new("/" + name, "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a setting of editor.image; it takes upload and recordType."));
        if (parameters?["recordType"] is { } recordType && !RecordSql.IsModelKey(EntityJson.Str(recordType), out _, out _))
            errors.Add(new("/recordType", "wrong-type", "Def_Err_Type", "recordType is the address of the model (m.x) whose create or edit permission adds a picture."));
        if (parameters?["upload"] is not { } upload) return errors;
        if (upload is not JsonObject u) { errors.Add(new("/upload", "wrong-type", "Def_Err_Type", "upload is { \"profile\": \"image\", \"maxFileMb\": 10 }.")); return errors; }
        foreach (var (name, node) in u)
        {
            if (name == "profile") { if (EntityJson.Str(node) != "image") errors.Add(new("/upload/profile", "unknown-profile", "Def_Err_Type", "profile is image: the editor shows pictures only.")); }
            else if (name == "maxFileMb") { if (!(node is JsonValue v && v.TryGetValue<int>(out var mb) && mb is >= 1 and <= MaxFileMb)) errors.Add(new("/upload/maxFileMb", "range", "Def_Err_Range", $"maxFileMb is a whole number from 1 to {MaxFileMb}.")); }
            else errors.Add(new("/upload/" + name, "unknown-property", "Def_Err_UnknownProperty", "upload has profile and maxFileMb."));
        }
        return errors;
    }

    /// <summary>SCRUM-1302 (G-CE): whether the user holds the create or the edit permission of the model <paramref name="recordType"/>.</summary>
    private async Task<bool> MayCreateOrEditAsync(string recordType, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        return await services.GetRequiredService<RecordTypeRegistry>().GetAsync(recordType, ct) is { IsModel: true } type
            && (await RecordAccess.CanWriteAsync(services, type, type.CreatePermission, roles, ct) || await RecordAccess.CanWriteAsync(services, type, type.EditPermission, roles, ct));
    }

    /// <summary>The one access decision of the run (the surface asks it too): with a recordType, the create or the edit permission of that model.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
        => EntityJson.Str(invocation.Parameters?["recordType"]) is not { } recordType || await MayCreateOrEditAsync(recordType, invocation.Roles, ct);

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (!await MayAsync(invocation, ct)) return ActionOutcome.Refused(NotAllowed);
        var file = invocation.Files?.FirstOrDefault(f => f.Field == Field);
        if (file is null || file.Length == 0) return ActionOutcome.Refused(Field, NoPicture);
        var limitMb = invocation.Parameters?["upload"]?["maxFileMb"] is JsonValue mv && mv.TryGetValue<int>(out var mb) ? mb : MaxFileMb;
        if (file.Length > limitMb * 1024L * 1024L) return ActionOutcome.Refused(Field, TooLarge(limitMb));
        var check = await guard.CheckAsync(UploadProfile.Image, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok) return ActionOutcome.Refused(Field, check.Error == UploadErrors.TooLarge ? TooLarge(limitMb) : NotAPicture);
        await using var content = file.Open();
        var address = await images.SaveAsync(ProtectedImageStore.LetterImages, check.FileName ?? file.FileName, content);
        return ActionOutcome.Done(returned: new Dictionary<string, string?> { ["result"] = address });
    }
}
