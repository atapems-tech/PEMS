using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Uploads;

namespace PEMS.Web.Definitions;

/// <summary>The pure parts of a model's file field, <c>{ "slug": "evidence", "type": "file", "profile": "attachment", "maxFileMb": 20 }</c>.</summary>
public static class RecordFiles
{
    public const string FileType = "file";

    /// <summary>The profile of a file field that names none: any attachment type of the upload policy.</summary>
    public const string DefaultProfile = "attachment";

    /// <summary>The largest <c>maxFileMb</c> a field may set (the limit of <c>file.upload</c> and <c>file.download</c>).</summary>
    public const int MaxFileMb = 500;

    public const string ActionSlug = "file";

    public const string Route = "/a/";   // the generic action host; its GET runs only inline file.download actions

    /// <summary>The storage folder of a model's files: <c>m/&lt;module&gt;/&lt;model&gt;</c>.</summary>
    public static string Folder(string module, string model) => "m/" + module + "/" + model;

    public static string ActionKey(string module, string model) => Slug.Address(module, model, ActionSlug);

    /// <summary>The definition check of a field's file properties, with pointers under <paramref name="at"/> (for example <c>/fields/3</c>).</summary>
    public static IReadOnlyList<DefinitionFieldError> Check(JsonObject field, string at)
    {
        var errors = new List<DefinitionFieldError>();
        var isFile = Str(field["type"]) == FileType;
        if (field.ContainsKey("profile"))
        {
            if (!isFile) errors.Add(new(at + "/profile", "not-applicable", "Def_Err_Type", "profile is a property of a file field only."));
            else if (Str(field["profile"]) is not { } profile || !FileUploadAction.ProfileNames.Contains(profile, StringComparer.Ordinal))
                errors.Add(new(at + "/profile", "unknown-profile", "Def_Err_Type", $"profile is one of: {string.Join(", ", FileUploadAction.ProfileNames)}."));
        }
        if (field.ContainsKey("maxFileMb"))
        {
            if (!isFile) errors.Add(new(at + "/maxFileMb", "not-applicable", "Def_Err_Type", "maxFileMb is a property of a file field only."));
            else if (LimitOf(field) is null) errors.OutOfRange(at + "/maxFileMb", $"maxFileMb is a whole number from 1 to {MaxFileMb}.");
        }
        return errors;
    }

    /// <summary>The field's <c>maxFileMb</c> when it is a whole number from 1 to 500; null otherwise (no limit of its own: the setting's).</summary>
    public static int? LimitOf(JsonObject field)
        => WholeNumber(field["maxFileMb"]) is { } mb and >= 1 and <= MaxFileMb ? mb : null;

    public static JsonObject UploadParameters(string module, string model, JsonObject field)
    {
        var parameters = new JsonObject
        {
            ["field"] = Str(field["slug"]),
            ["profile"] = Str(field["profile"]) ?? DefaultProfile,
            ["folder"] = Folder(module, model),
        };
        if (LimitOf(field) is { } mb) parameters["maxFileMb"] = mb;
        parameters["required"] = On(field["required"]);
        return parameters;
    }

    /// <summary>The <c>src</c> of a preview of a stored file: <c>/a/m.x.file?key=...&amp;id=...</c> (IB6 uses it for <c>def:entity-file-preview</c>).</summary>
    public static string PreviewSrc(string module, string model, string key, string? id = null)
        => Route + ActionKey(module, model) + "?key=" + Uri.EscapeDataString(key) + (string.IsNullOrEmpty(id) ? "" : "&id=" + Uri.EscapeDataString(id));

    /// <summary>Whether a served file is shown in the page: PDF, raster images and text, the rule of <c>/Files/Preview</c>
    /// (<see cref="UploadPolicy.IsInlineSafe"/>); every other type is a download.</summary>
    public static bool ShownInline(string? fileName) => UploadPolicy.IsInlineSafe(fileName);
}
