using System.Globalization;
using PEMS.Application.Definitions;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// The file host (6b of the definition-only sprint): <c>GET /x/{key}</c> answers a file or JSON from the data source definition {key} (provider <c>operation-file</c>): the query values are the arguments the definition names
/// as <c>param:x</c>. The operation answers a file when its result has Bytes (with FileName and ContentType), otherwise its result as JSON. The definition and the operation decide who may; a user without the right gets 403,
/// an unknown key or a missing argument 404. Nothing is cached by the browser or a proxy.
/// </summary>
[Route("x/{key}")]
public sealed class FileHostController(IDefinitionStore store, IDefinitionAccess access, OperationReader reader, ICurrentUserService currentUser) : Controller
{
    private static readonly Regex KeyShape = new("^[a-z0-9][a-z0-9._-]{0,80}$", RegexOptions.Compiled);

    [HttpGet("")]
    public async Task<IActionResult> Get([FromRoute] string key, CancellationToken ct)
    {
        if (!KeyShape.IsMatch(key)) return NotFound();
        var roles = User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList();
        var published = await store.GetPublishedAsync("data-source", key, "core", ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root || DataSourceDefinitionKind.Str(root["provider"]) is not ("operation-file" or "pdf" or PEMS.Web.Definitions.RecordObjectProvider.ProviderKey or WorkbookProvider.ProviderKey or PEMS.Web.Definitions.RowsTreeProvider.ProviderKey or RowsJsonProvider.ProviderKey or LinkToProvider.ProviderKey or ObjectJsonProvider.ProviderKey or CodeImageProvider.ProviderKey)) return NotFound();
        if (!await access.CanOpenAsync("data-source", key, DataSourceDefinitionKind.Str(root["permission"]), roles, ct) || !PEMS.Web.Definitions.DefinitionRoles.Allow(root, roles)) return Forbid();

        if (DataSourceDefinitionKind.Str(root["provider"]) == "pdf") return await PdfAsync(root, roles, ct);
        if (DataSourceDefinitionKind.Str(root["provider"]) == WorkbookProvider.ProviderKey)   // SCRUM-1067, SCRUM-1069: an Excel file of the rows of grid data sources
        {
            var file = await WorkbookProvider.RunAsync(HttpContext.RequestServices.GetRequiredService<DataSourceExecutor>(), root["parameters"] as JsonObject ?? [],
                Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.OrdinalIgnoreCase), CultureInfo.CurrentUICulture, roles, currentUser.UserName, ct);
            if (file.Status != DataStatus.Ok) return NoFile(file.Status);
            Response.Headers.CacheControl = "no-store";
            return File(file.Bytes, WorkbookProvider.ContentType, file.FileName);
        }
        // SCRUM-1087: the rows of a grid source as JSON, an object put together from several, or the page something leads to
        if (DataSourceDefinitionKind.Str(root["provider"]) is RowsJsonProvider.ProviderKey or LinkToProvider.ProviderKey or ObjectJsonProvider.ProviderKey or CodeImageProvider.ProviderKey)
        {
            var given = new DataSourceRequest(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, currentUser.UserName, new Dictionary<string, string?>(),
                Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal));
            var inputs = root["parameters"] as JsonObject ?? [];
            Response.Headers.CacheControl = "no-store";
            if (DataSourceDefinitionKind.Str(root["provider"]) == LinkToProvider.ProviderKey)
                return await LinkToProvider.PathAsync(HttpContext.RequestServices, inputs, given, ct) is { } path && Url.IsLocalUrl(path) ? LocalRedirect(path) : NotFound();
            if (DataSourceDefinitionKind.Str(root["provider"]) == CodeImageProvider.ProviderKey)   // SCRUM-1374: a stored text drawn as a barcode or a QR code
            {
                var (picture, closed) = await CodeImageProvider.ReadAsync(HttpContext.RequestServices, inputs, given, ct);
                if (picture is not { } drawn) return closed ? Forbid() : NotFound();
                Response.Headers.ContentDisposition = $"inline; filename=\"{System.Text.RegularExpressions.Regex.Replace(drawn.FileName, @"[^\w.\-]", "_")}\"";
                return File(drawn.Bytes, drawn.ContentType);
            }
            if (DataSourceDefinitionKind.Str(root["provider"]) == ObjectJsonProvider.ProviderKey)
            {
                var (whole, barred) = await ObjectJsonProvider.ReadAsync(HttpContext.RequestServices, inputs, given, ct);
                return barred ? Forbid() : whole is null ? NotFound() : Json(whole);
            }
            var (rows, refused) = await RowsJsonProvider.ReadAsync(HttpContext.RequestServices, inputs, given, ct);
            return refused ? Forbid() : rows is null ? NotFound() : Json(rows);
        }
        // SCRUM-1250 (wave 2, P24): one record as a JSON object (provider record-object); the model's read right decides, the property names are the definition's
        if (DataSourceDefinitionKind.Str(root["provider"]) == PEMS.Web.Definitions.RecordObjectProvider.ProviderKey)
        {
            var asked = new DataSourceRequest(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, currentUser.UserName, new Dictionary<string, string?>(),
                Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal));
            var answer = root["parameters"] is JsonObject objectParameters ? await PEMS.Web.Definitions.RecordObjectProvider.ReadAsync(HttpContext.RequestServices, objectParameters, asked, ct) : null;
            if (answer is null) return Forbid();
            Response.Headers.CacheControl = "no-store";
            return Content(answer.ToJsonString(), "application/json; charset=utf-8");
        }
        // SCRUM-1111 (ERP finish B3): the rows of grid sources as nested JSON (provider rows-tree); each source keeps its own rights
        if (DataSourceDefinitionKind.Str(root["provider"]) == PEMS.Web.Definitions.RowsTreeProvider.ProviderKey)
        {
            var values = Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
            var asked = new DataSourceRequest(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, currentUser.UserName, new Dictionary<string, string?>(), values);
            if (root["parameters"] is not JsonObject treeParameters || await PEMS.Web.Definitions.RowsTreeProvider.ReadAsync(HttpContext.RequestServices, treeParameters, asked, values, ct) is not { } nested) return Forbid();
            Response.Headers.CacheControl = "no-store";
            return Content(nested.ToJsonString(), "application/json; charset=utf-8");
        }
        var parameters = (root["parameters"] as JsonObject)?.ToDictionary(p => p.Key, p => (string?)DataSourceDefinitionKind.Str(p.Value) ?? p.Value?.ToJsonString(), StringComparer.Ordinal) ?? new Dictionary<string, string?>();
        var query = Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
        OperationReader.Invoked invoked;
        try { invoked = await reader.InvokeAsync(parameters, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, currentUser.UserName, ct, query); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        if (!invoked.Allowed) return Forbid();
        if (invoked.NoInput || invoked.Answer is null) return NotFound();

        Response.Headers.CacheControl = "no-store";
        var type = invoked.Answer.GetType();
        if (type.GetProperty("RedirectUrl")?.GetValue(invoked.Answer) is string redirectUrl)      // SCRUM-841: an answer that leads on: only a path of this site, a refusal is a 404
            return type.GetProperty("Success")?.GetValue(invoked.Answer) is false || !Url.IsLocalUrl(redirectUrl) ? NotFound() : LocalRedirect(redirectUrl);
        if (type.GetProperty("Bytes")?.GetValue(invoked.Answer) is byte[] bytes)
        {
            if (type.GetProperty("Success")?.GetValue(invoked.Answer) is false) return NotFound();
            var contentType = type.GetProperty("ContentType")?.GetValue(invoked.Answer) as string ?? "application/octet-stream";
            var fileName = type.GetProperty("FileName")?.GetValue(invoked.Answer) as string;
            return parameters.GetValueOrDefault("disposition") == "inline" || fileName is null ? File(bytes, contentType) : File(bytes, contentType, fileName);
        }
        return Json(invoked.Answer);
    }

    /// <summary>The answer for a file whose rows were not given: refused rows (more than a file may hold) say so.</summary>
    private IActionResult NoFile(DataStatus status) => status switch
    {
        DataStatus.Forbidden => Forbid(),
        DataStatus.Invalid => BadRequest(PEMS.UI.Abstractions.TranslatableText.Of(("en", "The file could not be made from these filters. Narrow them and try again."),
            ("fa", "با این فیلترها فایل ساخته نشد. فیلترها را محدودتر کنید و دوباره تلاش کنید.")).Resolve(CultureInfo.CurrentUICulture)),
        _ => NotFound(),
    };

    /// <summary>SCRUM-839: a PDF from a layout definition: every dataset is a read operation run with the rights of the user (one that is refused refuses the file), then the one renderer draws the layout.</summary>
    private async Task<IActionResult> PdfAsync(JsonObject root, List<string> roles, CancellationToken ct)
    {
        var parameters = root["parameters"] as JsonObject ?? [];
        var query = Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
        var culture = CultureInfo.CurrentUICulture;
        var data = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var (name, spec) in parameters["datasets"] as JsonObject ?? [])
        {
            if (spec is not JsonObject op) continue;
            if (FileDatasets.IsSource(op))   // SCRUM-1069: the rows of a grid data source
            {
                var (status, found) = await FileDatasets.ReadAsync(HttpContext.RequestServices.GetRequiredService<DataSourceExecutor>(), op, query, culture.TwoLetterISOLanguageName, roles, currentUser.UserName, ct);
                if (status != DataStatus.Ok) return NoFile(status);
                data[name] = found;
                continue;
            }
            if (DataSourceDefinitionKind.Str(op["query"]) is { } queryName)   // SCRUM-1324 (G-DL): a named query, read with its own permission through the one path of the computed sources
            {
                var services = HttpContext.RequestServices;
                if (services.GetServices<PEMS.Application.Interfaces.INamedQuery>().FirstOrDefault(q => string.Equals(q.Name, queryName, StringComparison.Ordinal)) is not { } named) return NotFound();
                var (args, missing, _) = ComputedSources.Bind(ComputedSources.Args((op["args"] as JsonObject)?.ToJsonString()), null, query);
                IReadOnlyList<IReadOnlyDictionary<string, object?>>? rows;
                try { rows = await ComputedSources.ReadAsync(services, named, args, missing, [], null, roles, currentUser.UserName, culture.TwoLetterISOLanguageName, ct); }
                catch (UnauthorizedAccessException) { return Forbid(); }   // the query refuses the record, as a refused read operation
                if (rows is null) return Forbid();
                if (missing) return NotFound();   // as a read operation with no input
                data[name] = System.Text.Json.JsonSerializer.SerializeToNode(rows, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) as JsonArray ?? [];
                continue;
            }
            var call = new Dictionary<string, string?> { ["model"] = DataSourceDefinitionKind.Str(op["model"]), ["action"] = DataSourceDefinitionKind.Str(op["action"]), ["args"] = (op["args"] as JsonObject)?.ToJsonString() };
            OperationReader.Invoked invoked;
            try { invoked = await reader.InvokeAsync(call, culture.TwoLetterISOLanguageName, roles, currentUser.UserName, ct, query); }
            catch (UnauthorizedAccessException) { return Forbid(); }
            if (!invoked.Allowed) return Forbid();
            if (invoked.NoInput || invoked.Answer is null) return NotFound();
            var node = System.Text.Json.JsonSerializer.SerializeToNode(invoked.Answer, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            data[name] = node is JsonArray array ? array : node is JsonObject one ? new JsonArray(one.DeepClone()) : [];
        }
        data.TryAdd(FileDatasets.Site, FileDatasets.SiteRow(HttpContext.RequestServices.GetRequiredService<IConfiguration>()));   // SCRUM-1082
        if (parameters["layout"] is not JsonObject layout) return NotFound();
        var bytes = PdfLayoutRenderer.Render(layout, data, culture);
        Response.Headers.CacheControl = "no-store";
        var fileName = DataSourceDefinitionKind.Str(parameters["fileName"]) is { } text ? System.Text.RegularExpressions.Regex.Replace(text, @"\{\{([A-Za-z0-9_.]+)\}\}", m => ValueOf(data, m.Groups[1].Value)) : null;
        fileName = string.IsNullOrWhiteSpace(fileName) ? "document" : System.Text.RegularExpressions.Regex.Replace(fileName, @"[^\w.\- ]", "_");
        return DataSourceDefinitionKind.Str(parameters["disposition"]) == "inline" ? File(bytes, "application/pdf") : File(bytes, "application/pdf", fileName + ".pdf");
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
