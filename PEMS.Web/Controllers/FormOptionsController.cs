using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// The choices of a searched form field (SCRUM-1384, <see cref="OptionSearch"/>): <c>GET /f/{key}/options/{field}?q=&amp;page=</c> with the query of the form's own address. Only who may open the form
/// gets an answer, from the source of the field and with the rights of the user, as the form itself would list them; a field that is not searched is not found.
/// </summary>
[Route("f/{key}/options/{field}")]
public sealed class FormOptionsController(DefinitionPipeline pipeline, FormOptionsHydrator options, ICurrentUserService currentUser) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromRoute] string key, [FromRoute] string field, [FromQuery] string? q, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var values = Request.Query.ToDictionary(v => v.Key, v => v.Value.ToString(), StringComparer.Ordinal);
        values[OptionSearch.OneField] = field;
        var request = new PipelineRequest("form", key, "core", CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
            User.Claims.Where(c => c.Type == ClaimTypes.Role).Select(c => c.Value).ToList(), currentUser.UserName, values);
        var form = await pipeline.RunAsync(request, ct);
        if (form.Status == PipelineStatus.Forbidden) return Forbid();
        var asked = (form.Resolved?.Payload["fields"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(f => EntityJson.Str(f["name"]) == field)?.Deserialize<FieldDescriptor>(PemsJson.Options);
        if (asked is not { Searched: true }) return NotFound();
        var found = await options.SearchAsync(key, asked, request, new OptionSearch(q, Math.Clamp(page, 1, OptionSearch.MaxPage)), ct);
        return Json(new
        {
            items = found.Take(OptionSearch.PageSize).Select(o => new { value = o.Value, text = o.Label.Resolve(CultureInfo.CurrentUICulture) }),
            hasMore = found.Count > OptionSearch.PageSize && page < OptionSearch.MaxPage
        });
    }
}
