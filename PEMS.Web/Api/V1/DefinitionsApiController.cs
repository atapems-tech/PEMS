using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;
using PEMS.Web.Security;

namespace PEMS.Web.Api.V1;

/// <summary>The definition store REST API (ADR-0009/0010/0011): create, edit with If-Match, validate, publish, roll back, export and import of UI
/// definitions. Designers and integrations are ordinary clients of it. The lifecycle rules live in <see cref="IDefinitionService"/>; every data change is
/// audited by the DbContext audit trail; publish and rollback need the permission "Approve" of the module "Definitions".</summary>
[Route(Prefix + "/definitions")]
public sealed class DefinitionsApiController(IDefinitionService service, IDefinitionImpact impact, DefinitionPublishGuard guard,
    IAuthorizationService authorization,
    ICurrentUserService currentUser) : ApiControllerBase
{
    private const string Module = "Definitions";

    private string Actor => currentUser.UserName ?? User.Identity?.Name ?? "unknown";

    [HttpGet]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<ApiPage<DefinitionResource>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("List definitions")]
    [EndpointDescription("Pages through definitions. Supports q, sort, filter[kind], filter[appKey], filter[published], fields, page and pageSize. "
        + ApiListQuery.CursorText)]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var asked = DefinitionListRequest.Read(Request.Query);
        if (asked.Errors.Count > 0) return ApiProblem.Validation(asked.Errors);
        var page = await service.ListAsync(asked.Query, ct);
        var items = page.Items.Select(s => ApiFields.Project(DefinitionResource.From(s, null, Array.Empty<string>()), asked.Asked.Fields)).ToList();
        return Ok(asked.Asked.Answer(items, page.Total, () => page.Items[^1].Id));
    }

    [HttpGet("{id:int}")]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<DefinitionResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [EndpointSummary("Get one definition")]
    [EndpointDescription("Returns the envelope with its versions and the actions the user may take; the ETag is the envelope revision.")]
    public async Task<IActionResult> Get(int id, CancellationToken ct)
        => await DetailResultAsync(await service.GetAsync(id, ct));

    [HttpGet("{id:int}/versions/{number:int}")]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<DefinitionVersionPayloadResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [EndpointSummary("Get one version with its payload")]
    [EndpointDescription("Returns any version (draft, published or retired) with its payload.")]
    public async Task<IActionResult> GetVersion(int id, int number, CancellationToken ct)
        => VersionResult(await service.GetVersionAsync(id, number, ct));

    [HttpGet("{id:int}/draft")]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<DefinitionVersionPayloadResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [EndpointSummary("Get the open draft")]
    [EndpointDescription("Returns the open draft (Draft or Validated) with its payload; the ETag is the draft revision.")]
    public async Task<IActionResult> GetDraft(int id, CancellationToken ct)
        => VersionResult(await service.GetDraftAsync(id, ct));

    [HttpGet("{id:int}/export")]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<DefinitionPackageResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [EndpointSummary("Export a definition")]
    [EndpointDescription("Returns a hash-checked package of the published version, or of the version given in the query.")]
    public async Task<IActionResult> Export(int id, [FromQuery] int? version, CancellationToken ct)
    {
        var r = await service.ExportAsync(id, version, ct);
        if (!r.Success) return DefinitionProblems.Of(r);
        return Ok(DefinitionPackageResource.From(r.Value!));
    }

    [HttpGet("{id:int}/upstream")]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<DefinitionUpstreamResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [EndpointSummary("Compare a customised shipped definition with the shipped one")]
    [EndpointDescription("For a definition that ships with the product: whether the customer changed it, whether a newer shipped version exists, "
        + "and the differences between the published payload and the shipped payload.")]
    public async Task<IActionResult> GetUpstream(int id, CancellationToken ct)
    {
        var r = await service.GetUpstreamAsync(id, ct);
        return r.Success ? Ok(DefinitionUpstreamResource.From(r.Value!)) : DefinitionProblems.Of(r);
    }

    [HttpGet("{id:int}/used-by")]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<DefinitionUsedByResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [EndpointSummary("Which published definitions use this one")]
    [EndpointDescription("The published definitions whose published version points at this definition (a page that renders a component definition, "
        + "a form that uses a data source, an action a form submits to). Read only.")]
    public async Task<IActionResult> UsedBy(int id, CancellationToken ct)
    {
        var d = await service.GetAsync(id, ct);
        if (!d.Success) return DefinitionProblems.Of(d);
        var users = await impact.UsedByAsync(d.Value!.Summary.Kind, d.Value.Summary.Key, ct);
        return Ok(new DefinitionUsedByResource(users.Select(u => new DefinitionUsageResource(u.Kind, u.Key, u.Role)).ToList()));
    }

    [HttpGet("{id:int}/references")]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<DefinitionReferencesResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [EndpointSummary("What this definition points at")]
    [EndpointDescription("The definitions the published version points at, each with whether it exists and is published. "
        + "A target that does not exist stops a publish of a draft that points at it. Read only.")]
    public async Task<IActionResult> References(int id, CancellationToken ct)
    {
        var d = await service.GetAsync(id, ct);
        if (!d.Success) return DefinitionProblems.Of(d);
        var targets = await impact.ReferencesAsync(id, ct);
        return Ok(new DefinitionReferencesResource(targets.Select(t => new DefinitionTargetResource(t.Kind, t.Key, t.Role, t.Exists)).ToList()));
    }

    [HttpPost("{id:int}/actions/precheck-publish")]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<ImpactReportResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [EndpointSummary("What publishing the draft would do")]
    [EndpointDescription("The verdict (allowed, warnings or blocked) and the findings of publishing the open draft: "
        + "missing or unpublished references and changes that would drop stored data. Changes nothing.")]
    public async Task<IActionResult> PrecheckPublish(int id, CancellationToken ct)
    {
        var d = await service.GetAsync(id, ct);
        return d.Success ? Ok(ImpactReportResource.From(await impact.PrecheckPublishAsync(id, ct))) : DefinitionProblems.Of(d);
    }

    [HttpPost("{id:int}/actions/precheck-rollback")]
    [ApiPermission(Module, "View")]
    [ProducesResponseType<ImpactReportResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [EndpointSummary("Whether an older version can be published again")]
    [EndpointDescription("The verdict and the findings of publishing the version toVersion again, against today's definitions: allowed, "
        + "warnings or blocked with the reasons. Changes nothing.")]
    public async Task<IActionResult> PrecheckRollback(int id, [FromBody] RollbackInput input, CancellationToken ct)
    {
        var d = await service.GetAsync(id, ct);
        if (!d.Success) return DefinitionProblems.Of(d);
        if (input.ToVersion is null or < 1) return NoVersion("Say which version to check.");
        return Ok(ImpactReportResource.From(await impact.PrecheckRollbackAsync(id, input.ToVersion.Value, ct)));
    }

    [HttpPost]
    [ReplaysFirstResponse]
    [ApiPermission(Module, "Create")]
    [ProducesResponseType<DefinitionResource>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Create a definition as a draft")]
    [EndpointDescription("Creates the envelope and a draft version 1. The kind is model, module, flow or screen; "
        + "the payload may be incomplete until validation.")]
    public async Task<IActionResult> Create([FromBody] DefinitionCreateInput input, CancellationToken ct)
    {
        var missing = Missing(("title", input.Title), ("payload", input.Payload));
        if (missing.Count > 0) return ApiProblem.Validation(missing);
        var r = await service.CreateAsync(new CreateDefinition(input.Kind ?? "", input.Key ?? "", input.AppKey ?? "core", input.Title.GetRawText(),
            Raw(input.Description), input.Payload.GetRawText(), input.ChangeSummary), Actor, ct);
        if (!r.Success) return DefinitionProblems.Of(r);
        SetRevisionETag(r.Value!.Summary.Revision);
        return Created($"/{Prefix}/definitions/{r.Value.Summary.Id}", await ResourceAsync(r.Value));
    }

    [HttpPut("{id:int}")]
    [ApiPermission(Module, "Edit")]
    [ProducesResponseType<DefinitionResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status412PreconditionFailed, ApiProblem.ContentType)]
    [EndpointSummary("Change title and description")]
    [EndpointDescription("Changes the title and description of the envelope. Needs If-Match with the envelope ETag.")]
    public Task<IActionResult> UpdateEnvelope(int id, [FromBody] DefinitionEnvelopeInput input, CancellationToken ct)
        => AtEnvelopeAsync(id, async revision =>
        {
            var missing = Missing(("title", input.Title));
            if (missing.Count > 0) return ApiProblem.Validation(missing);
            return await DetailResultAsync(await service.UpdateEnvelopeAsync(id, input.Title.GetRawText(), Raw(input.Description), revision, Actor, ct));
        }, ct);

    [HttpPut("{id:int}/draft")]
    [ApiPermission(Module, "Edit")]
    [ProducesResponseType<DefinitionVersionPayloadResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status412PreconditionFailed, ApiProblem.ContentType)]
    [EndpointSummary("Edit the draft")]
    [EndpointDescription("Replaces the payload of the open draft and sets it back to Draft status. Needs If-Match with the draft ETag.")]
    public Task<IActionResult> SaveDraft(int id, [FromBody] DefinitionDraftInput input, CancellationToken ct)
        => AtDraftAsync(id, async revision =>
        {
            var missing = Missing(("payload", input.Payload));
            if (missing.Count > 0) return ApiProblem.Validation(missing);
            return VersionResult(await service.SaveDraftAsync(id, input.Payload.GetRawText(), input.ChangeSummary, revision, Actor, ct));
        }, ct);

    [HttpDelete("{id:int}/draft")]
    [ApiPermission(Module, "Edit")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status412PreconditionFailed, ApiProblem.ContentType)]
    [EndpointSummary("Discard the draft")]
    [EndpointDescription("Deletes the open draft; the only version of a definition cannot be discarded. Needs If-Match.")]
    public Task<IActionResult> DiscardDraft(int id, CancellationToken ct)
        => AtDraftAsync(id, async revision =>
        {
            var r = await service.DiscardDraftAsync(id, revision, Actor, ct);
            return r.Success ? NoContent() : DefinitionProblems.Of(r);
        }, ct);

    [HttpPost("{id:int}/actions/create-draft")]
    [ApiPermission(Module, "Edit")]
    [ProducesResponseType<DefinitionVersionPayloadResource>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [EndpointSummary("Open a new draft")]
    [EndpointDescription("Clones the published version (or the given version) into a new draft. Needs If-Match with the envelope ETag.")]
    public Task<IActionResult> CreateDraft(int id, [FromBody] CreateDraftInput? input, CancellationToken ct)
        => AtEnvelopeAsync(id, async revision =>
        {
            var r = await service.CreateDraftAsync(id, input?.FromVersion, revision, Actor, ct);
            if (!r.Success) return DefinitionProblems.Of(r);
            SetRevisionETag(r.Value!.Info.Revision);
            return Created($"/{Prefix}/definitions/{id}/draft", DefinitionVersionPayloadResource.From(r.Value));
        }, ct);

    [HttpPost("{id:int}/actions/validate")]
    [ApiPermission(Module, "Edit")]
    [ProducesResponseType<DefinitionVersionPayloadResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Validate the draft")]
    [EndpointDescription("Checks the draft against its kind (components, options, limits) and records its references; "
        + "answers 422 with pointers when invalid. Needs If-Match with the draft ETag.")]
    public Task<IActionResult> Validate(int id, CancellationToken ct)
        => AtDraftAsync(id, async revision => VersionResult(await service.ValidateAsync(id, revision, Actor, ct)), ct);

    [HttpPost("{id:int}/actions/publish")]
    [ApiPermission(Module, "Approve")]
    [ProducesResponseType<DefinitionResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Publish the draft")]
    [EndpointDescription("Checks the references first (a missing or unpublished target answers 422 with the pointer), then validates and publishes the "
        + "draft as the current version; the previous version is retired. A change that only warns (a field changes type, a field becomes required) needs "
        + "?acknowledge=true and answers 409 without it. After the publish a smoke check runs; when it fails the previous version is published again "
        + "automatically (409 auto-rolled-back, change summary 'auto-rollback: reason'). Needs permission Approve and If-Match with the draft ETag.")]
    public Task<IActionResult> Publish(int id, [FromQuery] bool acknowledge, CancellationToken ct)
        => AtDraftAsync(id, async revision =>
        {
            var result = await guard.PublishAsync(id, revision, Actor, acknowledge, ct);
            return DefinitionProblems.Of(result) ?? await DetailResultAsync(result.Outcome!);
        }, ct);

    [HttpPost("{id:int}/actions/rollback")]
    [ApiPermission(Module, "Approve")]
    [ProducesResponseType<DefinitionResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Roll back to an older version")]
    [EndpointDescription("Publishes an older version again as a new version number; history is never rewritten. A version that no longer fits (it points at "
        + "a definition that is gone, or drops stored data) answers 422 with the pointers. Needs permission Approve and If-Match with the envelope ETag.")]
    public Task<IActionResult> Rollback(int id, [FromBody] RollbackInput input, CancellationToken ct)
        => AtEnvelopeAsync(id, async revision =>
        {
            if (input.ToVersion is not { } version || version < 1) return NoVersion("Say which version to publish again.");
            // the same check as in the editor; a version that is not there is refused by the store, in its own words
            var report = await impact.PrecheckRollbackAsync(id, version, ct);
            if (report.Blocked && report.Items.All(i => i.Path != "/toVersion")) return DefinitionProblems.Of(report);
            return await DetailResultAsync(await service.RollbackAsync(id, version, revision, Actor, ct));
        }, ct);

    [HttpPost("{id:int}/actions/reset-to-shipped")]
    [ApiPermission(Module, "Approve")]
    [ProducesResponseType<DefinitionResource>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [EndpointSummary("Reset a definition to the shipped version")]
    [EndpointDescription("Publishes the shipped payload again as a new version; the customer's versions stay in the history. "
        + "Needs permission Approve and If-Match with the envelope ETag.")]
    public Task<IActionResult> ResetToShipped(int id, CancellationToken ct)
        => AtEnvelopeAsync(id, async revision => await DetailResultAsync(await service.ResetToShippedAsync(id, revision, Actor, ct)), ct);

    [HttpPost("import")]
    [ReplaysFirstResponse]
    [ApiPermission(Module, "Create")]
    [ProducesResponseType<DefinitionImportResource>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status422UnprocessableEntity, ApiProblem.ContentType)]
    [EndpointSummary("Import definitions from a package")]
    [EndpointDescription("Checks every item (kind, payload, content hash) and creates drafts; nothing is published.")]
    public async Task<IActionResult> Import([FromBody] DefinitionPackageResource package, CancellationToken ct)
    {
        var r = await service.ImportAsync(package.ToPackage(), Actor, ct: ct);
        if (!r.Success) return DefinitionProblems.Of(r);
        return StatusCode(StatusCodes.Status201Created, new DefinitionImportResource(r.Value!.Created, r.Value.Updated, r.Value.DefinitionIds));
    }

    private static List<ApiFieldError> Missing(params (string Name, JsonElement Value)[] required) =>
        required.Where(r => r.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            .Select(r => new ApiFieldError("/" + r.Name, "required", "Def_Err_Required", $"{r.Name} is required.")).ToList();

    private static ObjectResult NoVersion(string message) => ApiProblem.Validation([new ApiFieldError("/toVersion", "required", "Def_Err_Required", message)]);

    private static string? Raw(JsonElement? text) => text is { ValueKind: not JsonValueKind.Null } given ? given.GetRawText() : null;

    private void SetRevisionETag(long revision) => Response.Headers.ETag = ApiETag.Format(BitConverter.GetBytes(revision));

    /// <summary>A write on the envelope: 404, then 428 without If-Match, then 412 when stale, all before the body is judged; else
    /// <paramref name="write"/> with the revision it must still match.</summary>
    private async Task<IActionResult> AtEnvelopeAsync(int id, Func<long, Task<IActionResult>> write, CancellationToken ct)
    {
        var r = await service.GetAsync(id, ct);
        return r.Success ? await AtRevisionAsync(r.Value!.Summary.Revision, write) : DefinitionProblems.Of(r);
    }

    private async Task<IActionResult> AtDraftAsync(int id, Func<long, Task<IActionResult>> write, CancellationToken ct)
    {
        var r = await service.GetDraftAsync(id, ct);
        return r.Success ? await AtRevisionAsync(r.Value!.Info.Revision, write) : DefinitionProblems.Of(r);
    }

    private async Task<IActionResult> AtRevisionAsync(long revision, Func<long, Task<IActionResult>> write)
        => ApiProblem.Precondition(Request, BitConverter.GetBytes(revision)) ?? await write(revision);

    private IActionResult VersionResult(DefinitionOutcome<DefinitionVersionPayload> r)
    {
        if (!r.Success) return DefinitionProblems.Of(r);
        SetRevisionETag(r.Value!.Info.Revision);
        return Ok(DefinitionVersionPayloadResource.From(r.Value));
    }

    private async Task<IActionResult> DetailResultAsync(DefinitionOutcome<DefinitionDetail> r)
    {
        if (!r.Success) return DefinitionProblems.Of(r);
        SetRevisionETag(r.Value!.Summary.Revision);
        return Ok(await ResourceAsync(r.Value));
    }

    private async Task<DefinitionResource> ResourceAsync(DefinitionDetail d)
    {
        async Task<bool> May(string action)
            => (await authorization.AuthorizeAsync(User, null, ApiPermissionAttribute.Prefix + Module + "." + action)).Succeeded;
        return DefinitionResource.From(d.Summary, d.Versions, DefinitionResource.Allowed(d, await May("Edit"), await May("Approve")));
    }
}
