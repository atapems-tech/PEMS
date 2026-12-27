using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// The file host (6b of the definition-only sprint): <c>GET /x/{key}</c> answers a file or JSON from the data source definition {key} (provider
/// <c>operation-file</c>): the query values are the arguments the definition names as <c>param:x</c>. The operation answers a file when its result has
/// Bytes (with FileName and ContentType), otherwise its result as JSON. The definition and the operation decide who may; a user without the right gets 403,
/// an unknown key or a missing argument 404. Nothing is cached by the browser or a proxy.
/// </summary>
[Route("x/{key}")]
public sealed class FileHostController(IDefinitionStore store, IDefinitionAccess access, OperationReader reader, ICurrentUserService currentUser) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Get([FromRoute] string key, CancellationToken ct)
    {
        if (!HostRequests.IsKey(key)) return NotFound();
        var published = await store.GetPublishedAsync("data-source", key, "core", ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root || AnswerOf(Str(root["provider"])) is not { } answer)
            return NotFound();
        var roles = User.Roles();
        if (!await access.CanOpenAsync("data-source", key, Str(root["permission"]), roles, ct) || !DefinitionRoles.Allow(root, roles)) return Forbid();
        return await answer(root["parameters"] as JsonObject, roles, ct);
    }

    private delegate Task<IActionResult> Answering(JsonObject? parameters, List<string> roles, CancellationToken ct);

    /// <summary>How the source of a provider is answered; null for a provider that does not answer here (a grid source is asked at <c>/d</c>).</summary>
    private Answering? AnswerOf(string? provider) => provider switch
    {
        "operation-file" => OperationAsync,
        "pdf" => PdfAsync,
        WorkbookProvider.ProviderKey => WorkbookAsync,
        RowsJsonProvider.ProviderKey => RowsAsync,
        ObjectJsonProvider.ProviderKey => ObjectAsync,
        LinkToProvider.ProviderKey => LinkAsync,
        CodeImageProvider.ProviderKey => PictureAsync,
        RecordObjectProvider.ProviderKey => RecordAsync,
        RowsTreeProvider.ProviderKey => TreeAsync,
        _ => null
    };

    private DataSourceRequest Asked(List<string> roles)
        => new(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, currentUser.UserName, new Dictionary<string, string?>(), Request.Query.Values());

    private void KeepNothing() => Response.Headers.CacheControl = "no-store";

    /// <summary>An Excel file of the rows of grid data sources.</summary>
    private async Task<IActionResult> WorkbookAsync(JsonObject? parameters, List<string> roles, CancellationToken ct)
    {
        var (status, bytes, fileName) = await WorkbookProvider.RunAsync(HttpContext.RequestServices.GetRequiredService<DataSourceExecutor>(), parameters ?? [],
            Request.Query.Values(StringComparer.OrdinalIgnoreCase), CultureInfo.CurrentUICulture, roles, currentUser.UserName, ct);
        if (status != DataStatus.Ok) return NoFile(status);
        KeepNothing();
        return File(bytes, WorkbookProvider.ContentType, fileName);
    }

    /// <summary>The rows of a grid source as JSON.</summary>
    private async Task<IActionResult> RowsAsync(JsonObject? parameters, List<string> roles, CancellationToken ct)
    {
        KeepNothing();
        var (rows, refused) = await RowsJsonProvider.ReadAsync(HttpContext.RequestServices, parameters ?? [], Asked(roles), ct);
        return refused ? Forbid() : rows is null ? NotFound() : Json(rows);
    }

    /// <summary>One JSON object put together from several sources.</summary>
    private async Task<IActionResult> ObjectAsync(JsonObject? parameters, List<string> roles, CancellationToken ct)
    {
        KeepNothing();
        var (whole, refused) = await ObjectJsonProvider.ReadAsync(HttpContext.RequestServices, parameters ?? [], Asked(roles), ct);
        return refused ? Forbid() : whole is null ? NotFound() : Json(whole);
    }

    /// <summary>The page something leads to; only a path of this site.</summary>
    private async Task<IActionResult> LinkAsync(JsonObject? parameters, List<string> roles, CancellationToken ct)
    {
        KeepNothing();
        return await LinkToProvider.PathAsync(HttpContext.RequestServices, parameters ?? [], Asked(roles), ct) is { } path && Url.IsLocalUrl(path)
            ? LocalRedirect(path) : NotFound();
    }

    /// <summary>A stored text drawn as a barcode or a QR code.</summary>
    private async Task<IActionResult> PictureAsync(JsonObject? parameters, List<string> roles, CancellationToken ct)
    {
        KeepNothing();
        var (picture, refused) = await CodeImageProvider.ReadAsync(HttpContext.RequestServices, parameters ?? [], Asked(roles), ct);
        if (picture is not { } drawn) return refused ? Forbid() : NotFound();
        Response.Headers.ContentDisposition = $"inline; filename=\"{Regex.Replace(drawn.FileName, @"[^\w.\-]", "_")}\"";
        return File(drawn.Bytes, drawn.ContentType);
    }

    /// <summary>One record as a JSON object; the model's read right decides, the property names are the definition's.</summary>
    private async Task<IActionResult> RecordAsync(JsonObject? parameters, List<string> roles, CancellationToken ct)
        => JsonOrForbid(parameters is null ? null : await RecordObjectProvider.ReadAsync(HttpContext.RequestServices, parameters, Asked(roles), ct));

    /// <summary>The rows of grid sources as nested JSON; each source keeps its own rights.</summary>
    private async Task<IActionResult> TreeAsync(JsonObject? parameters, List<string> roles, CancellationToken ct)
        => JsonOrForbid(parameters is null ? null : await RowsTreeProvider.ReadAsync(HttpContext.RequestServices, parameters, Asked(roles),
            Request.Query.Values(), ct));

    private IActionResult JsonOrForbid(JsonNode? answer)
    {
        if (answer is null) return Forbid();
        KeepNothing();
        return Content(answer.ToJsonString(), "application/json; charset=utf-8");
    }

    /// <summary>The answer of an operation: a file when it has Bytes, a redirect when it leads on, else JSON.</summary>
    private async Task<IActionResult> OperationAsync(JsonObject? parameters, List<string> roles, CancellationToken ct)
    {
        var call = parameters?.ToDictionary(p => p.Key, p => (string?)Str(p.Value) ?? p.Value?.ToJsonString(), StringComparer.Ordinal) ?? [];
        var (refused, answer) = await InvokeAsync(call, roles, ct);
        if (answer is null) return refused!;

        KeepNothing();
        // an answer that leads on: only to a path of this site; a refusal is not found
        if (Of(answer, "RedirectUrl") is string target) return Of(answer, "Success") is false || !Url.IsLocalUrl(target) ? NotFound() : LocalRedirect(target);
        if (Of(answer, "Bytes") is not byte[] bytes) return Json(answer);
        if (Of(answer, "Success") is false) return NotFound();
        var contentType = Of(answer, "ContentType") as string ?? "application/octet-stream";
        return call.GetValueOrDefault("disposition") == "inline" || Of(answer, "FileName") is not string fileName ? File(bytes, contentType)
            : File(bytes, contentType, fileName);
    }

    private static object? Of(object answer, string property) => answer.GetType().GetProperty(property)?.GetValue(answer);

    /// <summary>The answer of an operation run with the rights of the user, or why there is none.</summary>
    private async Task<(IActionResult? Refused, object? Answer)> InvokeAsync(Dictionary<string, string?> call, List<string> roles, CancellationToken ct)
    {
        OperationReader.Invoked invoked;
        try
        {
            invoked = await reader.InvokeAsync(call, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, currentUser.UserName,
                ct, Request.Query.Values());
        }
        catch (UnauthorizedAccessException) { return (Forbid(), null); }
        if (!invoked.Allowed) return (Forbid(), null);
        return invoked.NoInput || invoked.Answer is null ? (NotFound(), null) : (null, invoked.Answer);
    }

    /// <summary>The answer for a file whose rows were not given: refused rows (more than a file may hold) say so.</summary>
    private IActionResult NoFile(DataStatus status) => status switch
    {
        DataStatus.Forbidden => Forbid(),
        DataStatus.Invalid => BadRequest(TranslatableText.Of(("en", "The file could not be made from these filters. Narrow them and try again."),
            ("fa", "با این فیلترها فایل ساخته نشد. فیلترها را محدودتر کنید و دوباره تلاش کنید.")).Resolve(CultureInfo.CurrentUICulture)),
        _ => NotFound(),
    };

    /// <summary>A PDF from a layout definition: every dataset is read with the rights of the user (one that is refused refuses the file), then the one
    /// renderer draws the layout.</summary>
    private async Task<IActionResult> PdfAsync(JsonObject? parameters, List<string> roles, CancellationToken ct)
    {
        var data = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var (name, spec) in parameters?["datasets"] as JsonObject ?? [])
        {
            if (spec is not JsonObject dataset) continue;
            var (refused, rows) = await DatasetAsync(dataset, roles, ct);
            if (refused is not null) return refused;
            data[name] = rows;
        }
        data.TryAdd(FileDatasets.Site, FileDatasets.SiteRow(HttpContext.RequestServices.GetRequiredService<IConfiguration>()));
        if (parameters?["layout"] is not JsonObject layout) return NotFound();
        var bytes = PdfLayoutRenderer.Render(layout, data, CultureInfo.CurrentUICulture);
        KeepNothing();
        if (Str(parameters["disposition"]) == "inline") return File(bytes, "application/pdf");
        var fileName = Regex.Replace(Str(parameters["fileName"]) ?? "", @"\{\{([A-Za-z0-9_.]+)\}\}", m => ValueOf(data, m.Groups[1].Value));
        return File(bytes, "application/pdf", (string.IsNullOrWhiteSpace(fileName) ? "document" : Regex.Replace(fileName, @"[^\w.\- ]", "_")) + ".pdf");
    }

    /// <summary>The rows of one dataset: of a grid data source, or the answer of a read operation.</summary>
    private async Task<(IActionResult? Refused, JsonArray Rows)> DatasetAsync(JsonObject dataset, List<string> roles, CancellationToken ct)
    {
        if (FileDatasets.IsSource(dataset))
        {
            var (status, found) = await FileDatasets.ReadAsync(HttpContext.RequestServices.GetRequiredService<DataSourceExecutor>(),
                dataset, Request.Query.Values(),
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, currentUser.UserName, ct);
            return status == DataStatus.Ok ? (null, found) : (NoFile(status), []);
        }
        var call = new Dictionary<string, string?> { ["model"] = Str(dataset["model"]), ["action"] = Str(dataset["action"]),
            ["args"] = (dataset["args"] as JsonObject)?.ToJsonString() };
        var (refused, answer) = await InvokeAsync(call, roles, ct);
        if (answer is null) return (refused, []);
        return (null, JsonSerializer.SerializeToNode(answer, JsonSerializerOptions.Web) switch { JsonArray array => array,
            JsonObject one => new JsonArray(one.DeepClone()), _ => [] });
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
