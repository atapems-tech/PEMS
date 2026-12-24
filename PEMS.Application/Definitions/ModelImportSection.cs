using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1250 (wave 3, model basis, E1): the model's <c>import</c> section. A model that takes a register workbook states the import once:
/// <code>"import": { "mdr-import": { "label": { "fa": "MDR", "en": "MDR" }, "stage": { "file": "file", "folder": "mdr/imports", "maxRows": 20000, "sheets": {...}, ... }, "success": { fa, en },
///                    "review": "/p/staged-import-review?batchId={id}&amp;import=mdr-import", "back": "/p/mdr-import" } }</code>
/// and the six actions of the staged import are given from it, under the keys the review page and the import catalog already use: <c>{key}-stage</c> (<c>record.import.stage</c>, the
/// <c>stage</c> parameters plus the profile and the record type), <c>-commit</c>, <c>-discard</c>, <c>-reject</c>, <c>-template</c> and <c>-errors</c>. The profile is <c>{key}-stage</c>, the record type
/// is the model. <c>review</c> (where stage and commit go; default the staged import review of the key) and <c>back</c> (where discard and reject go; default <c>/p/{key}</c>) are optional, and so is <c>templateName</c> (SCRUM-1385): the file name of the template without its extension (default <c>{key}-template</c>).
/// Pure: <see cref="DefinitionSections.Expand"/> calls it; nothing here names a model.
/// </summary>
public static class ModelImportSection
{
    public const string Name = "import";

    /// <summary>The verbs of the staged import and the handler each one runs.</summary>
    public static readonly IReadOnlyList<(string Verb, string Handler)> Verbs =
    [
        ("stage", "record.import.stage"), ("commit", "record.import.commit"), ("discard", "record.import.discard"),
        ("reject", "record.import.reject"), ("template", "record.import.template"), ("errors", "record.import.errors"),
    ];

    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "label", "stage", "success", "review", "back", "templateName" };

    private static readonly IReadOnlyDictionary<string, (string Fa, string En)> Titles = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["stage"] = ("بارگذاری و مرحله‌بندی فایل رجیستر {0}", "Stage the {0} register workbook"),
        ["commit"] = ("ثبت نهایی ردیف‌های مرحله‌ای {0}", "Commit the staged {0} rows"),
        ["discard"] = ("دورریختن بسته مرحله‌ای {0}", "Discard the staged {0} batch"),
        ["reject"] = ("رد بسته مرحله‌ای {0}", "Reject the staged {0} batch"),
        ["template"] = ("دریافت قالب ایمپورت {0}", "Download the {0} import template"),
        ["errors"] = ("دریافت گزارش خطای ایمپورت {0}", "Download the {0} import error report"),
    };

    /// <summary>The profile name of an import key (the stage action's key: the profile lives in its parameters).</summary>
    public static string Profile(string importKey) => importKey + "-stage";

    /// <summary>The action keys an import key gives.</summary>
    public static IEnumerable<string> ActionKeys(string importKey) => Verbs.Select(v => importKey + "-" + v.Verb);

    /// <summary>The actions of the <c>import</c> section of a model payload, as held definitions (pointer <c>/import/{key}</c>); the problems of the section are added to <paramref name="problems"/>.</summary>
    public static IEnumerable<SectionedDefinition> Read(string modelKey, JsonObject payload, ICollection<DefinitionFieldError> problems)
    {
        if (payload[Name] is not { } node) yield break;
        if (node is not JsonObject imports) { problems.Add(new("/" + Name, "wrong-type", "Def_Err_Type", "import maps an import key to { label, stage, success, review, back, templateName }.")); yield break; }
        var head = payload["model"] as JsonObject;
        var record = Str(head?["module"]) is { } module && Str(head?["slug"]) is { } slug ? module + "." + slug : modelKey;
        foreach (var (key, value) in imports)
        {
            var at = "/" + Name + "/" + key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
            if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-z][a-z0-9]*(-[a-z0-9]+)*$")) { problems.Add(new(at, "invalid-key", "Def_Err_Key", "An import key is lowercase words joined by '-'.")); continue; }
            if (value is not JsonObject entry) { problems.Add(new(at, "wrong-type", "Def_Err_Type", "An import is { label, stage, success, review, back, templateName }.")); continue; }
            var bad = false;
            foreach (var extra in entry.Select(p => p.Key).Where(p => !Allowed.Contains(p))) { problems.Add(new(at + "/" + extra, "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a property of an import.")); bad = true; }
            if (entry["label"] is not JsonObject label || Str(label["fa"]) is not { } fa || Str(label["en"]) is not { } en) { problems.Add(new(at + "/label", "required", "Def_Err_Required", "label is the import's name as a text in fa and en.")); continue; }
            if (entry["stage"] is not JsonObject stage || stage.Count == 0) { problems.Add(new(at + "/stage", "required", "Def_Err_Required", "stage holds the parameters of the staging (file, folder, sheets, columns, ...).")); continue; }
            if (stage.Any(p => p.Key is "profile" or "recordType" or "redirect")) { problems.Add(new(at + "/stage", "overlap", "Def_Err_Overlap", "profile, recordType and redirect are given by the engine (key, model, review).")); continue; }
            if (bad) continue;
            var review = Str(entry["review"]) ?? $"/p/staged-import-review?batchId={{id}}&import={key}";
            var back = Str(entry["back"]) ?? "/p/" + key;
            foreach (var (verb, handler) in Verbs)
            {
                var parameters = new JsonObject();
                if (verb == "stage")
                {
                    parameters["profile"] = Profile(key);
                    parameters["recordType"] = record;
                    foreach (var (name, v) in stage) parameters[name] = v?.DeepClone();
                    parameters["redirect"] = review;
                }
                else
                {
                    parameters["recordType"] = record;
                    parameters["profile"] = Profile(key);
                    if (verb is "template" or "errors") parameters["get"] = true;
                    if (verb == "template" && Str(entry["templateName"]) is { } name) parameters["fileName"] = name;
                    if (verb is "commit" or "discard" or "reject" or "errors") parameters["batchField"] = "id";
                    if (verb == "commit") parameters["redirect"] = review;
                    if (verb is "discard" or "reject") parameters["redirect"] = back;
                }
                var action = new JsonObject { ["kind"] = "handler", ["handler"] = handler, ["parameters"] = parameters };
                if (verb == "stage" && entry["success"] is JsonObject success) action["success"] = success.DeepClone();
                var (tfa, ten) = Titles[verb];
                var title = new JsonObject { ["fa"] = string.Format(System.Globalization.CultureInfo.InvariantCulture, tfa, fa), ["en"] = string.Format(System.Globalization.CultureInfo.InvariantCulture, ten, en) };
                yield return new SectionedDefinition("action", key + "-" + verb, action.ToJsonString(), title.ToJsonString(), title.ToJsonString(), 1, at);
            }
        }
    }

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
