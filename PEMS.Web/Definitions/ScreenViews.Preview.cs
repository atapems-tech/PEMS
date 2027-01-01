using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The preview beside a list: its page, its cells, its upload and its files.</summary>
public static partial class ScreenViews
{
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
                    ["inputs"] = new JsonObject { ["label"] = EngineJson("screen.export"), ["href"] = exportUrl },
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

    // ---- the preview of a record's file

    /// <summary>The component template a preview expands to (reused as it is: no new template).</summary>
    public const string PreviewTemplate = "def:entity-file-preview";

    /// <summary>The preview instance: <c>def:entity-file-preview</c> with the previewed file at the screen's source, a row <c>{ id, src, title }</c>.</summary>
    private static JsonObject PreviewInstance(string screenKey) => new()
    {
        ["id"] = InstanceId,
        ["component"] = PreviewTemplate,
        ["inputs"] = new JsonObject
        {
            ["id"] = screenKey.Replace('.', '-') + "-preview", ["url"] = "/d/" + screenKey + "?f.id={{params.id|url}}", ["idField"] = "id",
            ["srcField"] = "src", ["titleField"] = "title",
        },
    };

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

    /// <summary>The previewed file among the file rows of one record. Null when none is left.</summary>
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

    // ---- the files of a record

    /// <summary>The attachments instance: <c>def:related-table</c> (reused) over the rows of the screen's source (<c>f.id</c>: the record), newest first, the
    /// name linking to the file's <c>/a/</c> address (shown in the page for PDF, images and text, else downloaded), and the upload date.</summary>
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
                ["label"] = EngineJson("screen.uploadFile"),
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
            ["title"] = EngineJson("screen.files"),
            ["url"] = "/d/" + screenKey + "?f.id={{params.id|url}}",
            ["idField"] = "id",
            ["columns"] = new JsonArray(
                new JsonObject { ["key"] = "name", ["header"] = EngineJson("screen.file"), ["width"] = 300,
                    ["href"] = "{raw.preview}" },
                new JsonObject { ["key"] = "created-at", ["header"] = EngineJson("screen.uploaded"), ["type"] = "datetime",
                    ["width"] = 160 },
                new JsonObject { ["key"] = "created-by", ["header"] = EngineJson("screen.by"), ["width"] = 160 }),
        },
    };

    public static string OwnerOf(string modelKey, int id) => $"{modelKey}/{id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The files of a record as the list shows them: newest first (upload time, then id), each with <c>name</c> (the <c>name</c> field, else the
    /// stored file's name) and <c>preview</c>, the <c>/a/</c> address of its file field (<see cref="RecordFiles.PreviewSrc"/>).</summary>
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
