using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using PEMS.Application.Definitions;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Web.Api.V1;

/// <summary>The REST API of every published model, over the same definitions as its screens (<see cref="ModelApi"/>). A model that is not published, or whose
/// module is switched off, is not found; so is a part its screens do not offer: a save that adds no rows, a delete, an export or a step. The address of an
/// API of its own (<c>/api/v1/definitions</c>) wins over the address of a model.</summary>
[Route(Prefix + "/{module}/{model}")]
public sealed class ModelApiController(ModelApi api, IRowVersions versions) : ApiControllerBase
{
    private const string Row = "{id:int:min(1)}";

    [HttpGet]
    [ModelPermission(ModelApi.Rows)]
    [ProducesResponseType<ApiPage<JsonObject>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("List the rows")]
    [EndpointDescription("Pages through the rows the user may see. Supports q, sort, filter[field] (a value, or operator:value), fields, page and pageSize. "
        + ApiListQuery.CursorText)]
    public async Task<IActionResult> List([FromRoute] string module, [FromRoute] string model, CancellationToken ct)
    {
        if (ModelApi.KeyOf(module, model) is not { } key || await api.NamesAsync(key, ct) is not { } names) return ApiProblem.NotFound();
        var asked = ApiListQuery.Read(Request.Query, names, out var errors);
        if (errors.Count > 0) return ApiProblem.Validation(errors);
        var read = await api.QueryAsync(key, ModelApi.Grid(asked), ct);
        if (read.Status != DataStatus.Ok) return ModelProblems.Of(read);
        var rows = read.Items ?? [];
        return Ok(asked.Answer(rows.Select(r => ApiFields.Project(r, asked.Fields)).ToList(), read.Total,
            () => RecordLookups.Id(GridRows.Of(rows[^1]).GetValueOrDefault("id"))!.Value));
    }

    [HttpGet(Row)]
    [ModelPermission(ModelApi.Rows)]
    [ProducesResponseType<object>(StatusCodes.Status200OK)]
    [EndpointSummary("Get one row")]
    [EndpointDescription("Returns one row with its ETag and the actions the signed-in user may take on it.")]
    public async Task<IActionResult> Get([FromRoute] string module, [FromRoute] string model, [FromRoute] int id, CancellationToken ct)
        => ModelApi.KeyOf(module, model) is { } key && await ReadAsync(key, id, ct) is { } row ? Ok(row) : ApiProblem.NotFound();

    [HttpGet("export")]
    [ModelPermission(ModelApi.Export)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Export the rows")]
    [EndpointDescription("Returns the rows as a file. Supports q, sort and filter[field], as the list; with the cursor of a list, only the "
        + "rows after it.")]
    public async Task<IActionResult> Export([FromRoute] string module, [FromRoute] string model, CancellationToken ct)
    {
        if (ModelApi.KeyOf(module, model) is not { } key || await api.NamesAsync(key, ct) is not { } names) return ApiProblem.NotFound();
        var asked = ApiListQuery.Read(Request.Query, names, out var errors);
        if (Request.Query.ContainsKey("limit"))
            errors.Add(new ApiFieldError("/limit", "no-limit", "Api_Err_NoLimit", "A file has every row; use a filter or a cursor."));
        if (errors.Count > 0) return ApiProblem.Validation(errors);
        var result = await api.RunAsync(ModelApi.Export, key, ModelApi.Grid(asked), ct);
        return result.Outcome?.File is { } file ? File(file.Content, file.ContentType, file.FileName) : ModelProblems.Of(result);
    }

    [HttpPost]
    [ReplaysFirstResponse]
    [ModelPermission(ModelApi.Save)]
    [Consumes("application/json")]
    [ProducesResponseType<object>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Create a row")]
    [EndpointDescription("Creates a row and answers 201 with Location and ETag. A repeated Idempotency-Key with the same body returns the first answer.")]
    public async Task<IActionResult> Create([FromRoute] string module, [FromRoute] string model, [FromBody] JsonElement body, CancellationToken ct)
    {
        if (ModelApi.KeyOf(module, model) is not { } key || await api.SaveAsync(key, create: true, ct) is not { } save) return ApiProblem.NotFound();
        var posted = save.Whole(body, await api.NamesAsync(key, ct), replaces: false, api.Roles);
        if (Refusal(posted) is { } refusal) return refusal;
        posted.Values.Remove("id");   // the id is the database's
        var result = await api.RunAsync(ModelApi.Save, key, posted.Values, ct);
        if (result.Status != ActionStatus.Ok) return ModelProblems.Of(result);
        if (!int.TryParse(result.Outcome?.Returned?.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return StatusCode(StatusCodes.Status201Created);
        return Created($"/{Prefix}/{module}/{model}/{id}", await ReadAsync(key, id, ct));
    }

    [HttpPut(Row)]
    [ModelPermission(ModelApi.Save)]
    [Consumes("application/json")]
    [ProducesResponseType<object>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Replace a row")]
    [EndpointDescription("Replaces the fields the user may write: one the body does not name is emptied. Needs If-Match with the ETag of the last read.")]
    public async Task<IActionResult> Replace([FromRoute] string module, [FromRoute] string model, [FromRoute] int id, [FromBody] JsonElement body,
        CancellationToken ct)
        => ModelApi.KeyOf(module, model) is { } key && await api.SaveAsync(key, create: false, ct) is { } save
            ? await WriteAsync(key, id, ModelApi.Save, save.Whole(body, await api.NamesAsync(key, ct), replaces: true, api.Roles), ct) : ApiProblem.NotFound();

    [HttpPatch(Row)]
    [ModelPermission(ModelApi.Save)]
    [Consumes("application/merge-patch+json")]
    [ProducesResponseType<object>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Change some fields of a row")]
    [EndpointDescription("JSON Merge Patch (application/merge-patch+json): absent fields stay, null empties a field. Needs If-Match.")]
    public async Task<IActionResult> Patch([FromRoute] string module, [FromRoute] string model, [FromRoute] int id, [FromBody] JsonElement body,
        CancellationToken ct)
        => ModelApi.KeyOf(module, model) is { } key && await api.SaveAsync(key, create: false, ct) is { } save
            ? await WriteAsync(key, id, ModelApi.Save, save.Patch(body, await api.NamesAsync(key, ct)), ct) : ApiProblem.NotFound();

    [HttpDelete(Row)]
    [ModelPermission(ModelApi.Delete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [EndpointSummary("Delete a row")]
    [EndpointDescription("Deletes the row; one that other records use, or whose rules refuse it, gives 409. Needs If-Match.")]
    public async Task<IActionResult> Delete([FromRoute] string module, [FromRoute] string model, [FromRoute] int id, CancellationToken ct)
    {
        if (ModelApi.KeyOf(module, model) is not { } key || !await api.ExistsAsync(ModelApi.Delete, key, ct)) return ApiProblem.NotFound();
        // only the confirmation of the sign-in comes in the body of a delete
        var confirmed = (await ActionValues.ReadAsync(Request, ct)).Values.Where(v => v.Key == ModelSave.Confirmation);
        return await HoldAsync(key, id, ModelApi.Delete, new ModelBody(new(confirmed), []), null, ct) ?? NoContent();
    }

    [HttpPost(Row + "/actions/{step}")]
    [ModelPermission(ModelApi.Step)]
    [Consumes("application/json")]
    [ProducesResponseType<object>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Take a step of the workflow")]
    [EndpointDescription("Takes the step and answers with the row. The body may carry a comment and the fields the step asks. A step that does not leave the "
        + "present status gives 409. Needs If-Match.")]
    public async Task<IActionResult> Act([FromRoute] string module, [FromRoute] string model, [FromRoute] int id, [FromRoute] string step,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JsonElement? body, CancellationToken ct)
    {
        if (ModelApi.KeyOf(module, model) is not { } key || !Slug.IsValid(step) || !await api.ExistsAsync(ModelApi.Step, key, ct)) return ApiProblem.NotFound();
        var posted = body is { } given ? ModelBody.Read(given) : ModelBody.Empty;
        posted.Values["transition"] = step;
        return await WriteAsync(key, id, ModelApi.Step, posted, ct, async () => await api.StepRefusalAsync(key, id, step, ct) is { } refused
            ? ModelProblems.Of(refused) : null);
    }

    /// <summary>A change of the row, answered with the row as it is then; without a body when the user does not see it any more.</summary>
    private async Task<IActionResult> WriteAsync(string key, int id, string address, ModelBody posted, CancellationToken ct,
        Func<Task<IActionResult?>>? first = null)
        => await HoldAsync(key, id, address, posted, first, ct) ?? (await ReadAsync(key, id, ct) is { } row ? (IActionResult)Ok(row) : NoContent());

    /// <summary>Runs the action on the row while nobody else can change it: 404 for a row the user does not see, 428 without If-Match, 412 when it names an
    /// older version, then what <paramref name="first"/> and the body have against it. Null when it was done.</summary>
    private async Task<IActionResult?> HoldAsync(string key, int id, string address, ModelBody posted, Func<Task<IActionResult?>>? first, CancellationToken ct)
    {
        posted.Values["id"] = id.ToString(CultureInfo.InvariantCulture);
        IActionResult done = NoContent();
        var answer = await versions.HoldAsync<IActionResult>(key, id, api.Roles, api.UserName,
            version => version is null ? ApiProblem.NotFound() : ApiProblem.Precondition(Request, version) ?? Refusal(posted),
            async () =>
            {
                if (first is not null && await first() is { } refused) return (ActionOutcome.NotPermitted, refused);
                var result = await api.RunAsync(address, key, posted.Values, ct);
                return result.Status == ActionStatus.Ok ? (result.Outcome ?? ActionOutcome.Done(), done)
                    : (result.Outcome ?? ActionOutcome.NotPermitted, ModelProblems.Of(result, bodiless: address == ModelApi.Delete));
            }, ct);
        return ReferenceEquals(answer, done) ? null : answer;
    }

    private static IActionResult? Refusal(ModelBody posted)
        => posted.TooLarge ? ApiProblem.Build(StatusCodes.Status413PayloadTooLarge, "too-large", "The body has more values than one request may carry.")
            : posted.Errors.Count > 0 ? ApiProblem.Validation(posted.Errors) : null;

    /// <summary>The row with its ETag. The version is read first: a row changed in between has the older one, so a write that names it is refused.</summary>
    private async Task<object?> ReadAsync(string key, int id, CancellationToken ct)
    {
        var version = await versions.OfAsync(key, id, api.Roles, api.UserName, ct);
        if (version is null || await api.RowAsync(key, id, ct) is not { } row) return null;
        Response.Headers.ETag = ApiETag.Format(version);
        return row;
    }
}
