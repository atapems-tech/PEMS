using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The file host: <c>GET /x/{key}</c> answers a file or JSON from the data source definition {key}, by the answer of its provider (<see
/// cref="FileAnswers"/>). The definition and what it asks decide who may: a user without the right gets 403, an unknown key, a provider that does not answer
/// here or a missing argument 404. Nothing is cached by the browser or a proxy.</summary>
[Route("x/{key}")]
public sealed class FileHostController(IDefinitionStore store, IDefinitionAccess access, ICurrentUserService currentUser) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Get([FromRoute] string key, CancellationToken ct)
    {
        if (!HostRequests.IsKey(key)) return NotFound();
        var published = await store.GetPublishedAsync("data-source", key, "core", ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root || FileAnswers.Of(Str(root["provider"])) is not { } answer)
            return NotFound();
        var roles = User.Roles();
        if (!await access.CanOpenAsync("data-source", key, Str(root["permission"]), roles, ct) || !DefinitionRoles.Allow(root, roles)) return Forbid();
        Response.Headers.CacheControl = "no-store";
        return await answer(new(HttpContext.RequestServices, root["parameters"] as JsonObject, roles, currentUser.UserName, Request.Query, Url, ct));
    }
}
