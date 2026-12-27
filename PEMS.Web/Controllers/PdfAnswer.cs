using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using PEMS.Web.Definitions;

namespace PEMS.Web.Controllers;

/// <summary>A PDF from a layout definition: every dataset is read with the rights of the user (one that is refused refuses the file), then the one renderer
/// draws the layout.</summary>
internal static class PdfAnswer
{
    public static async Task<IActionResult> AnswerAsync(FileAsked asked)
    {
        var data = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var (name, spec) in asked.Parameters["datasets"] as JsonObject ?? [])
        {
            if (spec is not JsonObject dataset) continue;
            var (refused, rows) = await DatasetAsync(asked, dataset);
            if (refused is not null) return refused;
            data[name] = rows;
        }
        data.TryAdd(FileDatasets.Site, FileDatasets.SiteRow(asked.Services.GetRequiredService<IConfiguration>()));
        if (asked.Parameters["layout"] is not JsonObject layout) return new NotFoundResult();
        var bytes = PdfLayoutRenderer.Render(layout, data, FileAsked.Culture);
        if (Str(asked.Parameters["disposition"]) == "inline") return FileAnswers.File(bytes, "application/pdf");
        var fileName = Regex.Replace(Str(asked.Parameters["fileName"]) ?? "", @"\{\{([A-Za-z0-9_.]+)\}\}", m => ValueOf(data, m.Groups[1].Value));
        return FileAnswers.File(bytes, "application/pdf",
            (string.IsNullOrWhiteSpace(fileName) ? "document" : Regex.Replace(fileName, @"[^\w.\- ]", "_")) + ".pdf");
    }

    /// <summary>The rows of one dataset: of a grid data source, or the answer of a read operation.</summary>
    private static async Task<(IActionResult? Refused, JsonArray Rows)> DatasetAsync(FileAsked asked, JsonObject dataset)
    {
        if (FileDatasets.IsSource(dataset))
        {
            var (status, found) = await FileDatasets.ReadAsync(asked.Services.GetRequiredService<DataSourceExecutor>(), dataset, asked.Query.Values(),
                FileAsked.Culture.TwoLetterISOLanguageName, asked.Roles, asked.UserName, asked.Ct);
            return status == DataStatus.Ok ? (null, found) : (FileAnswers.NoFile(status), []);
        }
        var (refused, answer) = await FileAnswers.InvokeAsync(asked, new()
        {
            ["model"] = Str(dataset["model"]), ["action"] = Str(dataset["action"]), ["args"] = (dataset["args"] as JsonObject)?.ToJsonString(),
        });
        if (answer is null) return (refused, []);
        return (null, JsonSerializer.SerializeToNode(answer, JsonSerializerOptions.Web) switch
        {
            JsonArray array => array,
            JsonObject one => new JsonArray(one.DeepClone()),
            _ => [],
        });
    }

    private static string ValueOf(Dictionary<string, JsonArray> data, string path)
    {
        var dot = path.IndexOf('.');
        if (dot <= 0 || !data.TryGetValue(path[..dot], out var rows) || rows.Count == 0 || rows[0] is not JsonObject first) return "";
        JsonNode? cur = first;
        foreach (var part in path[(dot + 1)..].Split('.')) { cur = (cur as JsonObject)?[part]; if (cur is null) return ""; }
        return cur.ToString();
    }
}
