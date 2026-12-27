using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The preview beside a list: its page, its cells, its pins, its upload and its files.</summary>
public static partial class ScreenViews
{
    /// <summary>
    /// A derived page with the view of its screen. A list (template <c>entity-list</c>): the view (and its filter bar) replaces the grid, and the list's new
    /// and export buttons stay, with their permissions. A detail or any other page: the view is added after its parts, as a section.
    /// </summary>
    public static JsonObject Expand(ModelInfo model, string screenKey, JsonObject view, JsonObject page, ModelFlow? flow = null,
        IReadOnlyDictionary<string, string?>? targetTitles = null)
    {
        if (Str(page["template"]) == "entity-list")
        {
            var args = page["args"] as JsonObject ?? new JsonObject();
            var regions = new JsonObject { ["content"] = Parts(model, screenKey, view, flow, targetTitles) };
            var toolbar = new JsonArray();
            if (Str(args["newUrl"]) is { } newUrl)
            {
                var add = new JsonObject
                {
                    ["id"] = "new", ["component"] = "button", ["settings"] = new JsonObject { ["tone"] = "primary" },
                    ["inputs"] = new JsonObject { ["label"] = args["newLabel"]?.DeepClone() ?? DefaultTexts.Json(DefaultTexts.Text("new")), ["href"] = newUrl },
                };
                if (Str(args["newPermission"]) is { } permission) add["permission"] = permission;
                toolbar.Add(add);
            }
            if (Str(args["exportUrl"]) is { } exportUrl)
                toolbar.Add(new JsonObject
                {
                    ["id"] = "export", ["component"] = "button", ["settings"] = new JsonObject { ["tone"] = "neutral" },
                    ["inputs"] = new JsonObject { ["label"] = new JsonObject { ["en"] = "Export", ["fa"] = "خروجی" }, ["href"] = exportUrl },
                });
            if (toolbar.Count > 0) regions["toolbar"] = toolbar;
            var list = new JsonObject { ["layout"] = page["layout"]?.DeepClone() ?? JsonValue.Create("list-page") };
            if (page["permission"] is { } read) list["permission"] = read.DeepClone();
            list["regions"] = regions;
            return list;
        }
        var result = (JsonObject)page.DeepClone();
        if (result["regions"] is not JsonObject pageRegions) result["regions"] = pageRegions = new JsonObject();
        if (pageRegions["content"] is not JsonArray content) pageRegions["content"] = content = new JsonArray();
        content.Add(Instance(model, screenKey, view, flow));
        if (UploadButton(model, view) is { } upload) content.Add(upload);
        return result;
    }

    // ---- the preview of a record's file with its comment pins

    /// <summary>A pin posted for a file that is not the previewed file of its record (a pin on another file than the previewed one is refused).</summary>
    public static readonly TranslatableText PinOffPreview = Msg(
        "A pin is placed only on the previewed file of the record.", "نشانه فقط روی فایلِ در حال پیش‌نمایشِ رکورد گذاشته می‌شود.");

    /// <summary>A pin save by a user without the write right of the record the file belongs to (<c>save.permission: owner-edit</c>).</summary>
    public static readonly TranslatableText PinNotAllowed = Msg("You may not change this record.", "اجازه‌ی تغییر این رکورد را ندارید.");

    /// <summary>The component template a preview expands to (reused as it is: no new template).</summary>
    public const string PreviewTemplate = "def:entity-file-preview";

    /// <summary>
    /// The preview instance: <c>def:entity-file-preview</c> with the previewed file at the screen's source (<c>f.part=file</c>, a row <c>{ id, src, title
    /// }</c>), its pins (<c>f.part=pins</c>) when the view has pins, and the save of a pin when the view has <c>save</c>: <c>save.action</c> when it names one
    /// (until the pages convert, the existing pin actions keep numbering the comments), else the derived <c>preview.pin</c> at the screen's key
    /// (<see cref="MoveAction"/>). No save, read-only pins.
    /// </summary>
    private static JsonObject PreviewInstance(string screenKey, JsonObject view)
    {
        var source = "/d/" + screenKey + "?f.id={{params.id|url}}&f.part=";
        var inputs = new JsonObject { ["id"] = screenKey.Replace('.', '-') + "-preview", ["url"] = source + "file", ["idField"] = "id", ["srcField"] = "src",
            ["titleField"] = "title" };
        if (view["pins"] is JsonObject)
        {
            inputs["annotationsUrl"] = source + "pins";
            // the named action, else the derived pin save at the screen's key
            if (view["save"] is JsonObject save) inputs["saveUrl"] = "/a/" + (Str(save["action"]) is { Length: > 0 } action ? action : screenKey);
        }
        return new JsonObject { ["id"] = InstanceId, ["component"] = PreviewTemplate, ["inputs"] = inputs };
    }

    private static string? Cell(object? value) => value switch
    {
        null or DBNull => null,
        string s => s,
        DateTime d => d.ToString("s", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    /// <summary>Whether a row holds the <c>where</c> of a preview's file: each field <c>{ "eq": v }</c>, <c>{ "eq-ci": v }</c> (case ignored) or <c>{ "not": v
    /// }</c> (<c>{ "not": null }</c>: not empty).</summary>
    public static bool Holds(JsonObject? where, IReadOnlyDictionary<string, object?> row)
    {
        if (where is null) return true;
        foreach (var (field, node) in where)
        {
            if (node is not JsonObject condition || condition.Count != 1) return false;
            var (op, operand) = condition.Single();
            var value = Cell(row.GetValueOrDefault(field));
            var wanted = AsText(operand);
            var ok = op switch
            {
                "eq" => string.Equals(value, wanted, StringComparison.Ordinal),
                "eq-ci" => string.Equals(value, wanted, StringComparison.OrdinalIgnoreCase),
                "not" => wanted is null ? !string.IsNullOrEmpty(value) : !string.Equals(value, wanted, StringComparison.Ordinal),
                _ => false,
            };
            if (!ok) return false;
        }
        return true;
    }

    private static int Compare(object? a, object? b)
    {
        if (a is null or DBNull) return b is null or DBNull ? 0 : -1;
        if (b is null or DBNull) return 1;
        if (a is IConvertible && b is IConvertible && a is not string && b is not string && a is not DateTime && b is not DateTime)
            return Convert.ToDecimal(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(b, CultureInfo.InvariantCulture));
        return string.CompareOrdinal(Cell(a), Cell(b));   // dates as ISO text, so they sort as dates
    }

    /// <summary>
    /// The previewed file among the file rows of one record: those that hold <c>where</c> (and, with <c>src</c>, have that field set), the first by
    /// <c>order</c> (<c>-uploaded-at</c> newest first), a tie (or no order) going to the newest row (the highest id). Null when none is left. Eng-doc: the
    /// newest <c>.pdf</c> (case ignored); a register: the highest revision with a file, whatever its extension or upload date.
    /// </summary>
    public static IReadOnlyDictionary<string, object?>? PreviewedFile(JsonObject file, IEnumerable<IReadOnlyDictionary<string, object?>> rows)
    {
        var kept = rows.Where(r => Holds(file["where"] as JsonObject, r));
        if (Str(file["src"]) is { } src) kept = kept.Where(r => !string.IsNullOrEmpty(Cell(r.GetValueOrDefault(src))));
        var order = Str(file["order"]);
        var field = order?.TrimStart('-');
        var down = order?.StartsWith('-') == true;
        var sorted = kept.ToList();
        sorted.Sort((a, b) =>
        {
            var c = field is null ? 0 : Compare(a.GetValueOrDefault(field), b.GetValueOrDefault(field)) * (down ? -1 : 1);
            return c != 0 ? c : -Compare(a.GetValueOrDefault("id"), b.GetValueOrDefault("id"));
        });
        return sorted.FirstOrDefault();
    }

    private static readonly Regex Place = new(@"\{([a-z0-9][a-z0-9-]*)\}", RegexOptions.Compiled);

    /// <summary>The label of a pin: the <c>label</c> text with each <c>{field}</c> filled from the row (<c>{comment-no}: {comment-text}</c>), else the row's
    /// <c>note</c>.</summary>
    public static string Label(JsonObject pins, IReadOnlyDictionary<string, object?> row)
        => Str(pins["label"]) is { } template
            ? Place.Replace(template, m => Cell(row.GetValueOrDefault(m.Groups[1].Value)) ?? "")
            : Str(pins["note"]) is { } note ? Cell(row.GetValueOrDefault(note)) ?? "" : "";

    /// <summary>
    /// The pins of the previewed file, as the annotator reads them (<c>{ id, page, x, y, note }</c>, the note being the label): the pin rows of the record that
    /// have a page; with <c>pins.file</c> only those placed on the previewed file (a register: that revision), without it those of every file of the record
    /// (eng-doc).
    /// </summary>
    public static List<Dictionary<string, object?>> Pins(JsonObject pins, IEnumerable<IReadOnlyDictionary<string, object?>> rows, object? previewedId)
    {
        var page = Str(pins["page"]) ?? "page";
        var x = Str(pins["x"]) ?? "x";
        var y = Str(pins["y"]) ?? "y";
        var onFile = Str(pins["file"]);
        var result = new List<Dictionary<string, object?>>();
        foreach (var row in rows)
        {
            if (row.GetValueOrDefault(page) is null or DBNull) continue;
            if (onFile is not null && Cell(row.GetValueOrDefault(onFile)) != Cell(previewedId)) continue;
            result.Add(new Dictionary<string, object?>
            {
                ["id"] = row.GetValueOrDefault("id"), ["page"] = row.GetValueOrDefault(page), ["x"] = row.GetValueOrDefault(x),
                    ["y"] = row.GetValueOrDefault(y), ["note"] = Label(pins, row),
            });
        }
        return result;
    }

    /// <summary>
    /// The values a pin save writes on the pin model, or why not, in the order of the old pin actions: the write right of the record
    /// (<paramref name="ownerEdit"/>, <c>save.permission: owner-edit</c>; the pin model's own create right does not stand in for it), then the posted file must
    /// be the previewed file of its record (<paramref name="previewedOfOwner"/>). The record (<c>pins.owner</c>) comes from the posted file row, the file
    /// (<c>pins.file</c>) is that row, and page, x, y and the note are the posted ones.
    /// </summary>
    public static (Dictionary<string, object?>? Values, TranslatableText? Refusal) PinSave(JsonObject view, IReadOnlyDictionary<string, object?>? postedFile,
        IReadOnlyDictionary<string, object?>? previewedOfOwner, bool ownerEdit, IReadOnlyDictionary<string, string?> posted)
    {
        if (!ownerEdit) return (null, PinNotAllowed);
        if (view["file"] is not JsonObject file || view["pins"] is not JsonObject pins || postedFile is null || previewedOfOwner is null
            || Cell(postedFile.GetValueOrDefault("id")) is not { } fileId || fileId != Cell(previewedOfOwner.GetValueOrDefault("id")))
            return (null, PinOffPreview);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (Str(pins["owner"]) is { } owner && Str(file["owner"]) is { } fileOwner) values[owner] = postedFile.GetValueOrDefault(fileOwner);
        if (Str(pins["file"]) is { } onFile) values[onFile] = postedFile.GetValueOrDefault("id");
        foreach (var (name, field) in new[] { ("page", Str(pins["page"])), ("x", Str(pins["x"])), ("y", Str(pins["y"])), ("note", Str(pins["note"])) })
            if (field is not null) values[field] = posted.GetValueOrDefault(name);
        return (values, null);
    }

    // ---- the files of a record

    /// <summary>
    /// The attachments instance: <c>def:related-table</c> (reused) over the rows of the screen's source (<c>f.id</c>: the record), newest first, the name
    /// linking to the file's <c>/a/</c> address (shown in the page for PDF, images and text, else downloaded), and the upload date.
    /// </summary>
    /// <summary>
    /// the upload button of an attachments view: the file model's create form (<c>/m/x/new</c>, which carries the file and the reference fields) with the
    /// <c>owner</c> preset to the record shown (<c>?owner=m.x%2F{id}</c>). Shown to who may change the record (owner-edit, the model's edit permission); the
    /// save checks the file model's create right and the owner's edit right again (RecordFormInputs.CheckOwnersAsync). Null for any other view.
    /// </summary>
    public static JsonObject? UploadButton(ModelInfo model, JsonObject view)
    {
        if (Kind(view) != "attachments" || Str(view["model"]) is not { } files || files.Split('.') is not [var module, var slug]
            || Str(view["owner"]) is not { } owner) return null;
        return new JsonObject
        {
            ["id"] = "upload",
            ["component"] = "button",
            ["settings"] = new JsonObject { ["tone"] = "primary" },
            ["permission"] = model.EditPermission,
            ["inputs"] = new JsonObject
            {
                ["label"] = new JsonObject { ["en"] = "Upload a file", ["fa"] = "بارگذاری فایل" },
                ["href"] = "/" + module + "/" + slug + "/new?" + Uri.EscapeDataString(owner) + "=" + Uri.EscapeDataString(model.Key + "/")
                    + "{{params.id|url}}",
            },
        };
    }

    private static JsonObject AttachmentsInstance(string screenKey) => new()
    {
        ["id"] = InstanceId,
        ["component"] = "def:related-table",
        ["inputs"] = new JsonObject
        {
            ["id"] = screenKey.Replace('.', '-') + "-files",
            ["title"] = new JsonObject { ["en"] = "Files", ["fa"] = "فایل‌ها" },
            ["url"] = "/d/" + screenKey + "?f.id={{params.id|url}}",
            ["idField"] = "id",
            ["columns"] = new JsonArray(
                new JsonObject { ["key"] = "name", ["header"] = new JsonObject { ["en"] = "File", ["fa"] = "فایل" }, ["width"] = 300,
                    ["href"] = "{raw.preview}" },
                new JsonObject { ["key"] = "created-at", ["header"] = new JsonObject { ["en"] = "Uploaded", ["fa"] = "بارگذاری" }, ["type"] = "datetime",
                    ["width"] = 160 },
                new JsonObject { ["key"] = "created-by", ["header"] = new JsonObject { ["en"] = "By", ["fa"] = "توسط" }, ["width"] = 160 }),
        },
    };

    /// <summary>The owner value of a record in a reference field (A8): <c>m.x/id</c>.</summary>
    public static string OwnerOf(string modelKey, int id) => new ReferenceValue(modelKey, id).ToString();

    /// <summary>
    /// The files of a record as the list shows them: newest first (upload time, then id), each with <c>name</c> (the <c>name</c> field, else the stored file's
    /// name) and <c>preview</c>, the <c>/a/</c> address of its file field (<see cref="RecordFiles.PreviewSrc"/>); a row without a stored file has no preview.
    /// </summary>
    public static List<Dictionary<string, object?>> Attachments(IEnumerable<Dictionary<string, object?>> rows, string fileModelKey, string? nameField,
        string? fileField)
    {
        var (module, model) = fileModelKey.Split('.') is [var m, var x] ? (m, x) : (fileModelKey, "");
        var list = rows.OrderByDescending(r => ModelViews.Time(r.GetValueOrDefault("created-at")) ?? DateTime.MinValue)
            .ThenByDescending(r => RecordLookups.Id(r.GetValueOrDefault("id")) ?? 0).ToList();
        foreach (var row in list)
        {
            var key = fileField is null ? null : Cell(row.GetValueOrDefault(fileField));
            row["name"] = (nameField is null ? null : Cell(row.GetValueOrDefault(nameField))) ?? (key is null ? null : Path.GetFileName(key));
            row["preview"] = string.IsNullOrEmpty(key) ? null : RecordFiles.PreviewSrc(module, model, key, Cell(row.GetValueOrDefault("id")));
        }
        return list;
    }
}
