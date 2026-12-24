using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// SCRUM-1258 (W2-C of SCRUM-1250, design §3.4d): the API of a model, <c>/api/{module}/{model}</c>, over the same definitions as its screens (derived from the model unless written):
/// <list type="bullet">
/// <item><c>GET /api/m/x</c>: the rows of the grid data source <c>m.x</c> with the standard grid query (page, pageSize, sort, q, f.field=op:value), <c>{ items, total }</c>;</item>
/// <item><c>GET /api/m/x/{id}</c>: one row; <c>GET /api/m/x/export</c>: the rows as a file (action <c>m.x.export</c>, narrowed by the same query);</item>
/// <item><c>POST /api/m/x</c>: a new row (action <c>m.x.save</c>), <c>PUT /api/m/x/{id}</c>: a change, <c>DELETE /api/m/x/{id}</c>: a delete (action <c>m.x.delete</c>), with the antiforgery token.</item>
/// <item>SCRUM-1264: <c>POST /api/m/x/{id}/{transition}</c>: a step of the model's workflow (action <c>m.x.transition</c>), with the antiforgery token.</item>
/// </list>
/// The definitions decide who may (<c>m.x.read</c>, <c>m.x.write</c>); a model that is not published, or whose module is switched off, is a 404. The fixed <c>/api/v1</c> routes win over these.
/// SCRUM-1270: POST and PUT write what the model's forms offer and nothing more: <c>m.x.save</c> maps only the fields the forms show in that mode, a POST is refused (400) when no form adds rows
/// through it and a PUT when no form changes them, and a model whose forms post elsewhere has no <c>m.x.save</c> (404); the field write roles are the record engine's (SCRUM-1263).
/// SCRUM-1270: DELETE and the export run <c>m.x.delete</c> and <c>m.x.export</c>, which exist only while a screen offers them (a model with no screens offers both), so a model whose screens
/// offer no delete or no export answers 404 here too.
/// </summary>
[Route("api/{module}/{model}")]
public sealed class ModelApiController(DataSourceExecutor data, ActionExecutor actions, ICurrentUserService currentUser) : Controller
{
    private const int MaxBody = 65536;

    /// <summary>
    /// SCRUM-1283: what each route of this controller runs, by its method name: the grid data source <c>/d/{model}</c> or an action <c>/a/{model}.{verb}</c>, where <c>{model}</c> is the model's
    /// key <c>m.x</c>. The methods read the key they run from here (<see cref="Runs"/>), so the list is what the API does.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Runners = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [nameof(List)] = "/d/{model}", [nameof(One)] = "/d/{model}", [nameof(Export)] = "/a/{model}.export",
        [nameof(Create)] = "/a/{model}.save", [nameof(Update)] = "/a/{model}.save", [nameof(Delete)] = "/a/{model}.delete",
        [nameof(Transition)] = "/a/{model}." + ModelDefaults.TransitionSuffix,
    };

    /// <summary>SCRUM-1283: the address a route method runs for the model <paramref name="key"/> (<see cref="Runners"/>).</summary>
    public static string Runs(string method, string key) => Runners[method].Replace("{model}", key, StringComparison.Ordinal);

    /// <summary>The definition key of <see cref="Runs"/> (the address without its host prefix).</summary>
    private static string KeyRun(string method, string key) => Runs(method, key)[3..];

    private List<string> Roles() => User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList();

    private static string? KeyOf(string module, string model)
        => Slug.IsValid(module) && !Slug.IsReserved(SlugKinds.Module, module) && Slug.IsValid(model) && !Slug.IsReserved(SlugKinds.Model, model) ? Slug.Address(module, model) : null;

    [HttpGet("")]
    public async Task<IActionResult> List([FromRoute] string module, [FromRoute] string model, CancellationToken ct)
    {
        if (KeyOf(module, model) is not { } key) return NotFound();
        var query = Request.Query.Select(q => new KeyValuePair<string, string?>(q.Key, q.Value.ToString()));
        return Answer(await data.QueryAsync(KeyRun(nameof(List), key), query, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, Roles(), currentUser.UserName, "core", ct), all: true);
    }

    [HttpGet("{id:int:min(1)}")]
    public async Task<IActionResult> One([FromRoute] string module, [FromRoute] string model, [FromRoute] int id, CancellationToken ct)
    {
        if (KeyOf(module, model) is not { } key) return NotFound();
        var query = new[] { new KeyValuePair<string, string?>("f.id", "eq:" + id.ToString(CultureInfo.InvariantCulture)), new KeyValuePair<string, string?>("pageSize", "1") };
        return Answer(await data.QueryAsync(KeyRun(nameof(One), key), query, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, Roles(), currentUser.UserName, "core", ct), all: false);
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export([FromRoute] string module, [FromRoute] string model, CancellationToken ct)
    {
        if (KeyOf(module, model) is not { } key) return NotFound();
        var values = Request.Query.Where(q => q.Key.Length <= 64).Take(100).ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
        return await RunAsync(KeyRun(nameof(Export), key), values, ct);
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([FromRoute] string module, [FromRoute] string model, CancellationToken ct)
    {
        if (KeyOf(module, model) is not { } key) return NotFound();
        var values = await ValuesAsync(ct);
        values.Remove("id");   // a new row; the id is the database's
        return await RunAsync(KeyRun(nameof(Create), key), values, ct);
    }

    [HttpPut("{id:int:min(1)}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update([FromRoute] string module, [FromRoute] string model, [FromRoute] int id, CancellationToken ct)
    {
        if (KeyOf(module, model) is not { } key) return NotFound();
        var values = await ValuesAsync(ct);
        values["id"] = id.ToString(CultureInfo.InvariantCulture);
        return await RunAsync(KeyRun(nameof(Update), key), values, ct);
    }

    [HttpDelete("{id:int:min(1)}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete([FromRoute] string module, [FromRoute] string model, [FromRoute] int id, CancellationToken ct)
    {
        if (KeyOf(module, model) is not { } key) return NotFound();
        return await RunAsync(KeyRun(nameof(Delete), key), new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = id.ToString(CultureInfo.InvariantCulture) }, ct);
    }

    /// <summary>SCRUM-1264: <c>POST /api/m/x/{id}/{transition}</c> takes a transition of the model's workflow (action <c>m.x.transition</c>); the body may carry a <c>comment</c>.</summary>
    [HttpPost("{id:int:min(1)}/{transition}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Transition([FromRoute] string module, [FromRoute] string model, [FromRoute] int id, [FromRoute] string transition, CancellationToken ct)
    {
        if (KeyOf(module, model) is not { } key || !Slug.IsValid(transition)) return NotFound();
        var values = await ValuesAsync(ct);
        values["id"] = id.ToString(CultureInfo.InvariantCulture);
        values["transition"] = transition;
        return await RunAsync(KeyRun(nameof(Transition), key), values, ct);
    }

    private IActionResult Answer(DataResult result, bool all) => result.Status switch
    {
        DataStatus.Ok when all => Json(new { items = result.Items, total = result.Total }),
        DataStatus.Ok => result.Items is { Count: > 0 } items ? Json(items[0]) : NotFound(),
        DataStatus.Forbidden => Forbid(),
        DataStatus.Invalid => BadRequest(new { error = result.Error }),
        _ => NotFound(),
    };

    private async Task<Dictionary<string, string?>> ValuesAsync(CancellationToken ct)
    {
        if (!Request.HasJsonContentType())
            return Request.HasFormContentType
                ? Request.Form.Where(p => p.Key != "__RequestVerificationToken").Take(100).ToDictionary(p => p.Key, p => (string?)p.Value.ToString(), StringComparer.Ordinal)
                : new Dictionary<string, string?>(StringComparer.Ordinal);
        using var limited = new MemoryStream();
        await Request.Body.CopyToAsync(limited, ct);
        if (limited.Length is 0 or > MaxBody) return new Dictionary<string, string?>(StringComparer.Ordinal);
        limited.Position = 0;
        try
        {
            using var document = await System.Text.Json.JsonDocument.ParseAsync(limited, cancellationToken: ct);
            return ActionValues.FromJson(document.RootElement.Clone());
        }
        catch (System.Text.Json.JsonException) { return new Dictionary<string, string?>(StringComparer.Ordinal); }
    }

    private async Task<IActionResult> RunAsync(string actionKey, Dictionary<string, string?> values, CancellationToken ct)
    {
        var result = await actions.RunAsync(actionKey, new ActionInvocation(values, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, Roles(), currentUser.UserName, null,
            HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString()), "core", ct);
        if (result.Status == ActionStatus.Ok && result.Outcome?.File is { } produced) return File(produced.Content, produced.ContentType, produced.FileName);
        var text = (result.Status == ActionStatus.Ok ? result.Message : result.Outcome?.FormError ?? result.Outcome?.FieldErrors?.Values.FirstOrDefault())?.Resolve(CultureInfo.CurrentUICulture);
        return result.Status switch
        {
            ActionStatus.Ok => Json(new { ok = true, message = text, id = result.Outcome?.Returned?.GetValueOrDefault("id") }),
            ActionStatus.Refused => BadRequest(new { ok = false, error = text, errors = ErrorShape.FromOutcome(result.Outcome!, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) }),
            ActionStatus.StepUpRequired => StatusCode(428, new { ok = false, stepUp = true, options = result.StepUpOptionsJson, error = text }),
            ActionStatus.Forbidden => StatusCode(403, new { ok = false }),
            _ => NotFound(new { ok = false }),
        };
    }
}
