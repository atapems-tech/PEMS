using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The rows of a grid data source definition (ADR-0014): <c>GET /d/{key}</c> with the standard grid query (page, pageSize, sort, q,
/// f.field=op:value) answers <c>{ items, total }</c> for a component whose options name <c>/d/{key}</c> as its url (data grid, views); and <c>hasMore</c>,
/// true when rows follow the page (the tree picker). The definition decides which registered provider reads, who may, and the provider applies the row-level
/// rules; a user without the right gets 403 and no row.</summary>
[Route("d/{key}")]
public sealed class DataHostController(DataSourceExecutor executor, ICurrentUserService currentUser, ActionExecutor? actions = null,
    ILogger<DataHostController>? log = null, IDefinitionStore? store = null) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Rows([FromRoute] string key, CancellationToken ct)
    {
        if (!HostRequests.IsKey(key) || store?.IsOff("/d/" + key) == true) return NotFound();
        var roles = User.Roles();
        var query = Request.Query.Select(q => new KeyValuePair<string, string?>(q.Key, q.Value.ToString()));
        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var result = await executor.QueryAsync(key, query, culture, roles, currentUser.UserName, "core", ct);
        await OpenedAction.RunAsync(actions, result, culture, roles, currentUser.UserName, log, ct);
        return result.Status switch
        {
            DataStatus.Ok => Json(new { items = result.Items, total = result.Total, hasMore = result.HasMore, told = result.Told }),
            DataStatus.Forbidden => Forbid(),
            DataStatus.Invalid => BadRequest(new { error = result.Error, told = result.Told }),
            _ => NotFound()
        };
    }
}
