using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The file host: <c>GET /x/{key}</c> answers a file or JSON from the data source definition {key}, as its provider replies (<see
/// cref="IFileSource"/>). The definition and what it asks decide who may: a user without the right gets 403, an unknown key, a provider that does not answer
/// here or a missing argument 404. Nothing is cached by the browser or a proxy.</summary>
[Route("x/{key}")]
public sealed class FileHostController(IDefinitionStore store, IDefinitionAccess access, ICurrentUserService currentUser,
    IEnumerable<IDataSourceProvider> providers) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Get([FromRoute] string key, CancellationToken ct)
    {
        if (!HostRequests.IsKey(key)) return NotFound();
        var published = await store.GetPublishedAsync("data-source", key, "core", ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root
            || providers.OfType<IFileSource>().FirstOrDefault(p => p.Key == Str(root["provider"])) is not { } source)
            return NotFound();
        var roles = User.Roles();
        if (!await access.CanOpenAsync("data-source", key, Str(root["permission"]), roles, ct) || !DefinitionRoles.Allow(root, roles)) return Forbid();
        Response.Headers.CacheControl = "no-store";
        var request = new DataSourceRequest(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, currentUser.UserName,
            new Dictionary<string, string?>(), Request.Query.Values());
        return Answer(await source.ReplyAsync(HttpContext.RequestServices, root["parameters"] as JsonObject ?? [], request, ct));
    }

    private IActionResult Answer(FileReply reply) => reply switch
    {
        { File: { } file } => Answer(file),
        { Json: JsonNode node } => Content(node.ToJsonString(), "application/json; charset=utf-8"),
        { Json: { } json } => Json(json),
        { Path: { } path } => Url.IsLocalUrl(path) ? LocalRedirect(path) : NotFound(),   // only a path of this site is led to
        { Status: DataStatus.Forbidden } => Forbid(),
        // the rows were refused: more than a file may hold
        { Status: DataStatus.Invalid } => BadRequest(TranslatableText.Of(
            ("en", "The file could not be made from these filters. Narrow them and try again."),
            ("fa", "با این فیلترها فایل ساخته نشد. فیلترها را محدودتر کنید و دوباره تلاش کنید.")).Resolve(CultureInfo.CurrentUICulture)),
        _ => NotFound(),
    };

    private FileContentResult Answer(SourceFile file)
    {
        if (file is { Inline: true, Name: { } name })
            Response.Headers.ContentDisposition = $"inline; filename=\"{Regex.Replace(name, @"[^\w.\-]", "_")}\"";
        return new(file.Bytes, file.ContentType) { FileDownloadName = file.Inline ? null : file.Name };
    }
}
