using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Uploads;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1296 (E2 IB4a): the pure parts of a model's file field, <c>{ "slug": "evidence", "type": "file", "profile": "attachment", "maxFileMb": 20 }</c>. A file field stores the key the upload gave
/// (<c>nvarchar(400)</c>, RecordTypes) in the folder <c>m/&lt;module&gt;/&lt;model&gt;</c>. Nothing here is a new engine: the upload is <c>file.upload</c> (the upload guard of SCRUM-202 with the
/// profile, a generated stored name), the download is <c>file.download</c> (the folder as <c>prefix</c>, the owning row through <c>authorizeBy</c> on the model grid), shown in the page through
/// its <c>inline</c> mode on the GET route <c>GET /a/{key}</c>. This class only derives their settings from the field and checks the field's own properties; the binding into the model
/// definition, the derived form and the write pipeline is stream A's (A13, after A5).
/// </summary>
public static class RecordFiles
{
    /// <summary>The field type of a file.</summary>
    public const string FileType = "file";

    /// <summary>The profile of a file field that names none: any attachment type of the upload policy.</summary>
    public const string DefaultProfile = "attachment";

    /// <summary>The largest <c>maxFileMb</c> a field may set (the limit of <c>file.upload</c> and <c>file.download</c>).</summary>
    public const int MaxFileMb = 500;

    /// <summary>The last slug of the download action of a model: <c>m.x.file</c>.</summary>
    public const string ActionSlug = "file";

    /// <summary>The GET route of an inline file (ruling 1: <c>/f/</c> is the form host's).</summary>
    public const string Route = "/a/";   // SCRUM-1294: the generic action host; its GET runs only inline file.download actions

    /// <summary>The storage folder of a model's files: <c>m/&lt;module&gt;/&lt;model&gt;</c>.</summary>
    public static string Folder(string module, string model) => "m/" + module + "/" + model;

    /// <summary>The key of the download action of a model: <c>m.x.file</c>.</summary>
    public static string ActionKey(string module, string model) => Slug.Address(module, model, ActionSlug);

    /// <summary>
    /// The definition check of a field's file properties, with pointers under <paramref name="at"/> (for example <c>/fields/3</c>): <c>profile</c> is one of the upload profiles, <c>maxFileMb</c>
    /// a whole number from 1 to 500, and both belong to a <c>file</c> field only.
    /// </summary>
    public static IReadOnlyList<DefinitionFieldError> Check(JsonObject field, string at)
    {
        var errors = new List<DefinitionFieldError>();
        var isFile = EntityJson.Str(field["type"]) == FileType;
        if (field.ContainsKey("profile"))
        {
            if (!isFile) errors.Add(new(at + "/profile", "not-applicable", "Def_Err_Type", "profile is a property of a file field only."));
            else if (EntityJson.Str(field["profile"]) is not { } profile || !FileUploadAction.ProfileNames.Contains(profile, StringComparer.Ordinal))
                errors.Add(new(at + "/profile", "unknown-profile", "Def_Err_Type", $"profile is one of: {string.Join(", ", FileUploadAction.ProfileNames)}."));
        }
        if (field.ContainsKey("maxFileMb"))
        {
            if (!isFile) errors.Add(new(at + "/maxFileMb", "not-applicable", "Def_Err_Type", "maxFileMb is a property of a file field only."));
            else if (LimitOf(field) is null) errors.Add(new(at + "/maxFileMb", "range", "Def_Err_Range", $"maxFileMb is a whole number from 1 to {MaxFileMb}."));
        }
        return errors;
    }

    /// <summary>The field's <c>maxFileMb</c> when it is a whole number from 1 to 500; null otherwise (no limit of its own: the setting's).</summary>
    public static int? LimitOf(JsonObject field)
        => field["maxFileMb"] is JsonValue v && v.TryGetValue<int>(out var mb) && mb is >= 1 and <= MaxFileMb ? mb : null;

    /// <summary>
    /// The parameters of the <c>file.upload</c> step that stores the file of <paramref name="field"/>: the form field is the slug, the profile the field's (default attachment), the folder the
    /// model's, the field's own limit when it has one, and <c>required</c> as the field says. An edit without a new file uploads nothing and returns an empty key (the write keeps the old one, A13).
    /// </summary>
    public static JsonObject UploadParameters(string module, string model, JsonObject field)
    {
        var parameters = new JsonObject
        {
            ["field"] = EntityJson.Str(field["slug"]),
            ["profile"] = EntityJson.Str(field["profile"]) ?? DefaultProfile,
            ["folder"] = Folder(module, model),
        };
        if (LimitOf(field) is { } mb) parameters["maxFileMb"] = mb;
        parameters["required"] = field["required"] is JsonValue r && r.TryGetValue<bool>(out var required) && required;
        return parameters;
    }

    /// <summary>
    /// The download action <c>m.x.file</c> of the file field <paramref name="fieldSlug"/>: <c>file.download</c> with the model's folder as <c>prefix</c>, the owning row read through the model
    /// grid (<c>authorizeBy</c>: the data source <c>m.x</c> filtered by the field), <c>inline: true</c> so the GET route may show it, and the model's read permission.
    /// </summary>
    public static JsonObject DownloadAction(string module, string model, string fieldSlug) => new()
    {
        ["kind"] = "handler",
        ["handler"] = FileDownloadAction.HandlerKey,
        ["permission"] = ModelRecords.Permission(module, model, "read"),
        ["parameters"] = new JsonObject
        {
            ["prefix"] = Folder(module, model),
            ["authorizeBy"] = new JsonObject { ["dataSource"] = Slug.Address(module, model), ["filter"] = fieldSlug },
            ["inline"] = true,
        },
    };

    /// <summary>The <c>src</c> of a preview of a stored file: <c>/a/m.x.file?key=...&amp;id=...</c> (IB6 uses it for <c>def:entity-file-preview</c>).</summary>
    public static string PreviewSrc(string module, string model, string key, string? id = null)
        => Route + ActionKey(module, model) + "?key=" + Uri.EscapeDataString(key) + (string.IsNullOrEmpty(id) ? "" : "&id=" + Uri.EscapeDataString(id));

    /// <summary>Whether a served file is shown in the page: PDF, raster images and text, the rule of <c>/Files/Preview</c> (<see cref="UploadPolicy.IsInlineSafe"/>); every other type is a download.</summary>
    public static bool ShownInline(string? fileName) => UploadPolicy.IsInlineSafe(fileName);
}
