using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>
/// The one generic host of the form engine (SCRUM-578, ADR-0014): <c>/f/{key}</c> runs the pipeline for a form definition (resolve, authorize, hydrate), evaluates its conditions (ADR-0015) and renders it
/// with the form component; the post validates the values from the definition (both languages) and hands the valid ones to the action definition named by the form (SCRUM-437). Nothing about a form lives
/// in code: a changed definition is a changed form.
/// </summary>
[Route("f/{key}")]
public sealed class FormHostController(DefinitionPipeline pipeline, ActionExecutor actions, ICurrentUserService currentUser, IAntiforgery antiforgery, IPemsComponentRenderer renderer, ILogger<FormHostController> log, EntityRecordLoader? records = null, PEMS.Application.Definitions.PipelineBudgets? budgets = null, OperationReader? reader = null, CodePages? pages = null) : Controller
{
    private static readonly Regex KeyShape = new("^[a-z0-9][a-z0-9._-]{0,80}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Strict = new(PemsJson.Options);

    /// <summary>An edit form is a form whose action names an entity: <c>/f/{key}/{id}</c> loads the row (with the rights of the user) into the fields the action maps, and the post carries the id to the action.</summary>
    [HttpGet("{id?}")]
    public async Task<IActionResult> Index([FromRoute] string key, string? id, CancellationToken ct)
    {
        var loaded = await LoadAsync(key, id, ct);
        if (loaded.Early is NotFoundResult && await RouteTableExtensions.MovedAsync(this, ct) is { } moved) return moved;   // SCRUM-1270: an old form address the route table moved
        if (loaded.Early is not null) return loaded.Early;
        var values = loaded.Form!.Fields.Where(f => !string.IsNullOrEmpty(f.Name)).ToDictionary(f => f.Name, f => (string?)null, StringComparer.Ordinal);
        var routeId = Request.RouteValues.TryGetValue("id", out var rv) ? rv?.ToString() : null;
        if (routeId is not null && loaded.Form.Load is null)      // a form with its own load (SCRUM-818) does not read an entity of the catalog
        {
            var current = loaded.Form.ActionKey is null || records is null ? null : await records.LoadAsync(await actions.ParametersAsync(loaded.Form.ActionKey, "core", ct), routeId, loaded.Context.Roles, ct, loaded.Context.UserName);   // SCRUM-1154: the entity's row scope is the user's
            if (current is null) return NotFound();
            foreach (var (name, v) in current) if (values.ContainsKey(name)) values[name] = v;
        }
        try   // SCRUM-840: a load that refuses the user (a letter he may not see) is a refusal, not a crash
        {
            if (loaded.Form.Load is { Source: { } sourceKey } sourceLoad)
            {
                // SCRUM-1250 (wave 2): the saved values come from a grid data source (with its permission and the user's row rights): the first row fills the fields of the same name
                var given = Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
                if (id is not null) given["id"] = id;
                var result = await FormSourceLoad.ReadAsync(HttpContext.RequestServices, sourceKey, sourceLoad.Args, given, loaded.Context.Culture, loaded.Context.Roles, loaded.Context.UserName, ct);
                if (result.Status == DataStatus.Forbidden) return Forbid();
                if (result.Status != DataStatus.Ok) return NotFound();
                var first = FormSourceLoad.FirstRow(result);
                // SCRUM-1080: an address that names a record the load reads (?replyTo=7) and finds no row is not found, never an empty form
                if (first is null && (given.GetValueOrDefault("id") is not null || (sourceLoad.Args ?? new Dictionary<string, string>()).Values.Any(a => a.StartsWith("param:", StringComparison.Ordinal) && !string.IsNullOrEmpty(given.GetValueOrDefault(a[6..].TrimEnd('?')))))) return NotFound();
                if (first is not null) foreach (var (name, v) in first) if (values.ContainsKey(name)) values[name] = ShowLoaded(v, loaded.Form.Fields.First(f => f.Name == name).Kind);
            }
            else if (loaded.Form.Load is { Query: { } queryName } queryLoad)
            {
                // SCRUM-1321: the saved values come from a named query (with its permission), as from a read operation: the first row fills the fields of the same name
                var given = Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
                if (id is not null) given["id"] = id;
                var named = HttpContext.RequestServices.GetServices<PEMS.Application.Interfaces.INamedQuery>().FirstOrDefault(q => string.Equals(q.Name, queryName, StringComparison.Ordinal));
                if (named is null) return NotFound();
                var (queryArgs, queryMissing, _) = ComputedSources.Bind(
                    (queryLoad.Args ?? new Dictionary<string, string> { ["id"] = "param:id" }).ToDictionary(a => a.Key, a => (string?)a.Value, StringComparer.Ordinal), null, given);
                var queryRows = await ComputedSources.ReadAsync(HttpContext.RequestServices, named, queryArgs, queryMissing, [], null, loaded.Context.Roles, loaded.Context.UserName,
                    loaded.Context.Culture, ct);
                if (queryRows is null) return Forbid();
                if (queryRows.Count == 0 && id is not null) return NotFound();
                if (queryRows.Count > 0) foreach (var (name, v) in queryRows[0]) if (values.ContainsKey(name)) values[name] = ShowLoaded(v, loaded.Form.Fields.First(f => f.Name == name).Kind);
            }
            else if (loaded.Form.Load is { } load && reader is not null)
            {
                // SCRUM-818: the saved values come from a read operation (with the rights of the user); the first row fills the fields of the same name
                var query = Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
                if (id is not null) query["id"] = id;
                var parameters = new Dictionary<string, string?>
                {
                    ["model"] = load.Model, ["action"] = load.Action,
                    ["args"] = JsonSerializer.Serialize(load.Args ?? new Dictionary<string, string> { ["id"] = "param:id" })
                };
                var rows = await reader.ReadAsync(parameters, loaded.Context.Culture, loaded.Context.Roles, loaded.Context.UserName, ct, query);
                if (rows is null) return Forbid();
                if (rows.Count == 0 && id is not null) return NotFound();   // an id that gives no row is no record (without an id the form is a new one)
                if (rows.Count > 0) foreach (var (name, v) in rows[0]) if (values.ContainsKey(name)) values[name] = ShowLoaded(v, loaded.Form.Fields.First(f => f.Name == name).Kind);
            }
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        foreach (var (name, v) in Request.Query) if (values.ContainsKey(name)) values[name] = v.ToString();   // a link may pre-fill a field
        foreach (var f in loaded.Form.Fields) if (!string.IsNullOrEmpty(f.Default) && values.TryGetValue(f.Name, out var current0) && string.IsNullOrEmpty(current0)) values[f.Name] = f.Default;   // SCRUM-835: the starting value of a field nothing else filled
        return await Show(key, await ChosenAsync(loaded, values, ct), values, new Dictionary<string, TranslatableText>(), []);
    }

    /// <summary>SCRUM-1384: a searched field knows the options of its chosen values only.</summary>
    private async Task<Loaded> ChosenAsync(Loaded loaded, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
        => loaded.Form!.Fields.Where(f => f.Searched).ToList() is { Count: > 0 } searched
            ? loaded with { Options = await HttpContext.RequestServices.GetRequiredService<FormOptionsHydrator>().ChosenAsync(loaded.Form.Id, searched, loaded.Request!, loaded.Options, values, ct) } : loaded;

    /// <summary>A loaded value as the text of a field: a date field takes the date only; a text field keeps the time of a date and time.</summary>
    private static string? ShowLoaded(object? v, FieldKind kind) => v switch
    {
        null => null,
        DateTime d when kind == FieldKind.Date || d.TimeOfDay == TimeSpan.Zero => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        _ => EntityJson.Show(v)
    };

    // SCRUM-767: the slug comes from the address only ([FromRoute]); without it MVC takes a posted field named "key" first, and 17 shipped forms have one
    [HttpPost("{id?}")]
    [PEMS.Web.Security.Uploads.DefinitionUploadPolicy]   // SCRUM-596: a file field of a form is checked by the file.upload action with the profile the definition names
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit([FromRoute] string key, string? id, CancellationToken ct)
    {
        var loaded = await LoadAsync(key, id, ct);
        if (loaded.Early is not null) return loaded.Early;
        var form = loaded.Form!;
        var posted = form.Fields.ToDictionary(f => f.Name, f => (string?)(Request.Form.TryGetValue(f.Name, out var v) ? v.ToString() : null), StringComparer.Ordinal);   // only the declared names are read
        foreach (var f in form.Fields.Where(f => f.Mask is not null)) posted[f.Name] = FieldMask.Canonical(posted[f.Name]);   // a masked value is stored without separators (SCRUM-386)
        // the choices a Select accepts are the ones the data source gave this user, so the post is checked against the form as it was shown
        foreach (var fileField in form.Fields.Where(f => f.Kind == FieldKind.File))
            if (Request.HasFormContentType && Request.Form.Files.GetFile(fileField.Name) is { } uploaded) posted[fileField.Name] = uploaded.FileName;   // SCRUM-596: a chosen file is the value of its field (required, rules)
        loaded = await ChosenAsync(loaded, posted, ct);
        var shown = FormEngine.Effective(form, FormEngine.Evaluate(form, posted, loaded.Context), loaded.Options);
        var validation = FormEngine.Validate(shown, posted, loaded.Context);
        if (!validation.IsValid) return await Show(key, loaded, posted, validation.Errors, validation.FormErrors);

        var chosenAction = Request.Form.TryGetValue("__submit", out var picked) ? form.SubmitActions?.FirstOrDefault(a => a.Key == picked.ToString()) : null;   // SCRUM-840: only a button the definition names counts
        var chosen = chosenAction?.ActionKey;
        var actionKey = chosen ?? form.ActionKey;
        if (string.IsNullOrEmpty(actionKey)) return await Show(key, loaded, posted, validation.Errors, [TranslatableText.Of(("en", "This form has no action."), ("fa", "این فرم کنشی ندارد."))]);
        var actionValues = FormEngine.ActionValues(form, validation.Values);   // SCRUM-845 (F-g): a template picker only reopens the form
        var result = await actions.RunAsync(actionKey, ActionHostController.Invocation(Request, id is null ? actionValues : new Dictionary<string, string?>(actionValues) { ["id"] = id }, loaded.Context.Roles, loaded.Context.UserName), "core", ct);
        switch (result.Status)
        {
            case ActionStatus.Forbidden:
                TempData["Error"] = result.Outcome?.Reason?.Resolve(CultureInfo.CurrentUICulture);   // SCRUM-1383: the page that says "no access" shows which right is missing
                return Forbid();
            case ActionStatus.NotFound: log.LogWarning("Form definition {Key}: the action \"{Action}\" does not exist.", key, actionKey); return NotFound();
            case ActionStatus.StepUpRequired:
                // SCRUM-817: the same form comes back with the marker; pems-form-stepup.js runs the security-key ceremony and posts the form again with the answer
                return await Show(key, loaded, posted, new Dictionary<string, TranslatableText>(), [], stepUp: true);
            case ActionStatus.Refused:
                return await Show(key, loaded, posted, result.Outcome!.FieldErrors ?? new Dictionary<string, TranslatableText>(), result.Outcome.FormError is { } fe ? [fe] : []);
        }
        if (result.Outcome?.Secret is { } secret)
        {
            // SCRUM-816: a value shown once is rendered in this answer: no redirect, no TempData, nothing cached
            Response.Headers.CacheControl = "no-store, no-cache";
            Response.Headers.Pragma = "no-cache";
            var culture = CultureInfo.CurrentUICulture;
            return await pages!.ShowAsync(this, "values-shown-once", new CodePageData
            {
                Values = new Dictionary<string, string?> { ["title"] = secret.Title.Resolve(culture), ["back"] = string.IsNullOrEmpty(secret.BackUrl) ? "no" : "yes" },
                Parts = new Dictionary<string, object> { ["values"] = new { note = secret.Note, items = secret.Items }, ["back"] = new { label = secret.BackLabel, href = secret.BackUrl } }
            });
        }
        if (result.Message is { IsEmpty: false } message) TempData["Message"] = message.Resolve(CultureInfo.CurrentUICulture);
        if (chosenAction is { Next: true }) return LocalRedirect(Url.Content("~" + FormEngine.NextAddress(key, Request.Query.Select(q => new KeyValuePair<string, string?>(q.Key, q.Value.ToString())), chosenAction, validation.Values)));   // SCRUM-995: save and next
        var target = result.Redirect;
        return target is not null && Url.IsLocalUrl(target) ? LocalRedirect(target) : RedirectToAction(nameof(Index), new { key, id });
    }

    private sealed record Loaded(IActionResult? Early, FormDefinition? Form, FormRequestContext Context, IReadOnlyDictionary<string, IReadOnlyList<FieldOption>> Options, string? Title, PipelineRequest? Request = null);

    private async Task<Loaded> LoadAsync(string key, string? id, CancellationToken ct)
    {
        var context = new FormRequestContext(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, key,
            User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList(), currentUser.UserName);
        if (!KeyShape.IsMatch(key)) return new Loaded(NotFound(), null, context, new Dictionary<string, IReadOnlyList<FieldOption>>(), null);

        var requestValues = Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.Ordinal);   // SCRUM-820: optionsArgs read these (and the record id as "id")
        if (id is not null) requestValues["id"] = id;
        var request = new PipelineRequest("form", key, "core", context.Culture, context.Roles, context.UserName, requestValues);
        var result = await pipeline.RunAsync(request, ct);
        if (result.Status == PipelineStatus.NotFound) return new Loaded(NotFound(), null, context, new Dictionary<string, IReadOnlyList<FieldOption>>(), null);
        if (result.Status == PipelineStatus.Forbidden) return new Loaded(Forbid(), null, context, new Dictionary<string, IReadOnlyList<FieldOption>>(), null);

        HostDiagnostics.Report(log, HttpContext.TraceIdentifier, "form", key, result.Timings, result.Counts, budgets);   // SCRUM-577
        var form = result.Resolved!.Payload.Deserialize<FormDefinition>(Strict)!;
        var options = result.Resolved.Hydrated.TryGetValue(FormOptionsHydrator.OptionsKey, out var o) && o is IReadOnlyDictionary<string, IReadOnlyList<FieldOption>> map ? map : new Dictionary<string, IReadOnlyList<FieldOption>>();
        if (result.Resolved.Hydrated.TryGetValue(FormOptionsHydrator.ProblemsKey, out var p) && p is IEnumerable<string> problems)
            foreach (var problem in problems) log.LogWarning("Form definition {Key}: {Problem}", key, problem);
        // SCRUM-1225: a form with modes has one title per mode (the payload's, after the mode was applied); the definition's own title names the form in the store
        var title = result.Resolved.Hydrated.ContainsKey(FormModes.Property) ? (form.PageTitle ?? form.Title).Resolve(CultureInfo.CurrentUICulture) : PageRenderer.TitleOf(result.Resolved.Source.TitleJson, CultureInfo.CurrentUICulture);
        var query = id is null ? Request.QueryString : Request.QueryString.Add("id", id);
        var fields = form.Fields.Select(f => f.Searched ? f with { SearchUrl = Url.Content($"~/f/{key}/options/{f.Name}") + query } : f).ToList();
        return new Loaded(null, form with { Id = key, Action = Url.Action(nameof(Submit), new { key, id })! + Request.QueryString.Value, Fields = fields }, context, options, title, request);
    }

    private async Task<IActionResult> Show(string key, Loaded loaded, IReadOnlyDictionary<string, string?> values, IReadOnlyDictionary<string, TranslatableText> errors, IReadOnlyList<TranslatableText> formErrors, bool stepUp = false)
    {
        var conditions = FormEngine.Evaluate(loaded.Form!, values, loaded.Context);
        var shown = FormEngine.WithLinks(FormEngine.Effective(loaded.Form!, conditions, loaded.Options), values, loaded.Context);   // SCRUM-845: links get the current values
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        var hidden = conditions.Where(c => !c.Value.Visible).Select(c => c.Key).ToList();
        var rules = JsonSerializer.Serialize(new
        {
            user = new { name = loaded.Context.UserName, roles = loaded.Context.Roles },
            request = new { culture = loaded.Context.Culture, key },
            fields = shown.Fields.Select(f => new { name = f.Name, kind = f.Kind.ToString().ToLowerInvariant(), visible = f.Visible, requiredWhen = f.RequiredWhen, readOnlyWhen = f.ReadOnlyWhen, required = loaded.Form!.Fields.First(x => x.Name == f.Name).Required, readOnly = loaded.Form.Fields.First(x => x.Name == f.Name).ReadOnly })
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        var state = new FormState { Values = values, Errors = errors, Hidden = hidden, FormErrors = formErrors };
        var html = await renderer.RenderAsync("form", new Dictionary<string, object?> { ["Definition"] = shown, ["State"] = state, ["RequestToken"] = tokens.RequestToken, ["RequestTokenName"] = tokens.FormFieldName ?? "__RequestVerificationToken", ["RulesJson"] = rules }, CultureInfo.CurrentUICulture);
        ViewData["Title"] = loaded.Title ?? key;
        if (stepUp) html += "<div id=\"pems-stepup-marker\" hidden></div><script src=\"/js/webauthn.js\"></script><script src=\"/js/pems-form-stepup.js\"></script>";
        return View("~/Views/PageHost/Index.cshtml", new RenderedPage(html, loaded.Title, []));
    }
}

/// <summary>A stored action on its own (SCRUM-437): <c>POST /a/{key}</c> with the values of the action as form fields runs the action definition, for a button on a page that is not a form. Same rights, same handler.</summary>
[Route("a/{key}")]
public sealed class ActionHostController(ActionExecutor actions, ICurrentUserService currentUser) : Controller
{
    private static readonly Regex KeyShape = new("^[a-z0-9][a-z0-9._-]{0,80}$", RegexOptions.Compiled);

    /// <summary>
    /// The values of an HTML form post: every posted field as text. SCRUM-1270: a field the form lists in <c>__fields</c> (<see cref="PEMS.UI.Components.PemsField.CarriedFields"/>) and the browser
    /// did not post (an unchecked box, no box of a list checked) is posted empty, so a change of a model row clears it; a field the form does not carry is kept (RecordWriteAction.Apply).
    /// </summary>
    public static Dictionary<string, string?> FormValues(IFormCollection form)
    {
        const string carried = PEMS.UI.Components.PemsField.CarriedFields;
        var values = form.Where(p => p.Key is not ("__RequestVerificationToken" or "returnUrl" or carried)).ToDictionary(p => p.Key, p => (string?)p.Value.ToString(), StringComparer.Ordinal);
        if (form.TryGetValue(carried, out var names))
            foreach (var name in names.SelectMany(n => (n ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
                values.TryAdd(name, null);
        return values;
    }

    /// <summary>
    /// SCRUM-1294 (E2 IB4, owner ruling "more generic is better"): the stored actions a GET may run: only an inline <c>file.download</c> (<c>"inline": true</c>), whose produced file is shown in
    /// the page (an <c>&lt;iframe src&gt;</c> or <c>&lt;img src&gt;</c> needs a GET). Every other action stays POST only, with its antiforgery token.
    /// </summary>
    public static bool Servable(System.Text.Json.Nodes.JsonObject? action)
        => action is not null && DataSourceDefinitionKind.Str(action["handler"]) == FileDownloadAction.HandlerKey && FileDownloadAction.IsInline(action["parameters"] as System.Text.Json.Nodes.JsonObject);

    /// <summary>
    /// SCRUM-1250 (use train 1): a <c>file.export</c> that declares <c>"get": true</c>, a read only export a link downloads (saved under its name, as a function download is). SCRUM-1250 (wave 2 wire):
    /// the two read only file handlers of the staged import (<c>record.import.template</c>, <c>record.import.errors</c>) take the same <c>get</c>, so the review page links to them.
    /// </summary>
    public static bool ExportByGet(System.Text.Json.Nodes.JsonObject? action)
        => action is not null && DataSourceDefinitionKind.Str(action["handler"]) is FileExportAction.HandlerKey or StagedImportTemplateAction.HandlerKey or StagedImportErrorsAction.HandlerKey
            && FileExportAction.IsGet(action["parameters"] as System.Text.Json.Nodes.JsonObject);

    /// <summary>
    /// SCRUM-1294 (E2 IB4): <c>GET /a/{key}?key=...&amp;id=...</c> shows a stored file of an inline <c>file.download</c> action in the page, under the rule of <c>/Files/Preview</c> (PDF, images and
    /// text inline, every other type as an attachment); signed-in only (the global filter), the action's permission and row check as on POST. Anything else is not found, and a refusal (outside
    /// the folder, no readable row, not stored) is not found too, so a GET never tells why.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Show([FromRoute] string key, CancellationToken ct)
    {
        if (!KeyShape.IsMatch(key)) return NotFound();
        var action = await actions.ResolveAsync(key, "core", ct);
        var download = FunctionCallAction.ServableByGet(action, HttpContext.RequestServices)   // SCRUM-1324 (G-DL): a function that only answers a file (a document, a PDF)
            || ExportByGet(action);                                                           // SCRUM-1250: an export a link downloads
        if (!download && !Servable(action)) return NotFound();
        // the values of the download: the address's, except a name (the name decides the type served, so only the definition or the stored key gives it)
        var values = Request.Query.Where(q => q.Key != "fileName").ToDictionary(q => q.Key, q => (string?)q.Value.ToString(), StringComparer.Ordinal);
        var roles = User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList();
        var result = await actions.RunAsync(key, Invocation(Request, values, roles, currentUser.UserName), "core", ct);
        switch (result.Status)
        {
            case ActionStatus.Forbidden:
            case ActionStatus.StepUpRequired:      // a GET cannot run the security-key ceremony
                return Forbid();
            case ActionStatus.Ok when result.Outcome?.File is { Inline: true } file:
                PEMS.Web.Security.Uploads.SafeFileHeaders.Apply(Response, file.ContentType, file.FileName, inline: RecordFiles.ShownInline(file.FileName));
                return File(file.Content, file.ContentType);
            case ActionStatus.Ok when download && result.Outcome?.File is { } produced:   // SCRUM-1324 (G-DL): saved under its name, or shown when the function says so
                Response.Headers.CacheControl = "no-store";
                if (!produced.Inline) return File(produced.Content, produced.ContentType, produced.FileName);
                PEMS.Web.Security.Uploads.SafeFileHeaders.Apply(Response, produced.ContentType, produced.FileName, inline: RecordFiles.ShownInline(produced.FileName));
                return File(produced.Content, produced.ContentType);
            default:
                return NotFound();
        }
    }

    internal static ActionInvocation Invocation(HttpRequest request, IReadOnlyDictionary<string, string?> values, IReadOnlyCollection<string> roles, string? userName)
        => new(values, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, roles, userName, null, request.HttpContext.Connection.RemoteIpAddress?.ToString(), request.Headers.UserAgent.ToString(),
            HostFiles.From(request));

    [HttpPost("")]
    [PEMS.Web.Security.Uploads.DefinitionUploadPolicy]   // SCRUM-596: files of an action are checked by file.upload with the profile the definition names
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Run([FromRoute] string key, string? returnUrl, CancellationToken ct)
    {
        if (!KeyShape.IsMatch(key)) return NotFound();
        // the values of the action: form fields, or a JSON object (a kanban card move or a calendar drag posts { "id": ..., "to": ... }); only scalars, every value as text (SCRUM-620/772)
        var values = Request.HasJsonContentType()
            ? ActionValues.FromJson(await ReadJsonAsync(ct))
            : FormValues(Request.Form);
        var roles = User.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList();
        var result = await actions.RunAsync(key, Invocation(Request, values, roles, currentUser.UserName), "core", ct);
        if (result.Status == ActionStatus.Ok && result.Outcome?.File is { } produced) return File(produced.Content, produced.ContentType, produced.FileName);   // SCRUM-615: an export or a download
        if (Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            // A grid row action asks for JSON. Preserve the action contract: the client follows a declared
            // local redirect (refreshing sibling panels), and otherwise refreshes only its own grid.
            var text = (result.Status == ActionStatus.Ok ? result.Message : result.Outcome?.Reason)?.Resolve(CultureInfo.CurrentUICulture);
            return result.Status switch
            {
                ActionStatus.Ok => Json(new { ok = true, message = text, result = result.Outcome?.Returned?.GetValueOrDefault("result"), redirect = result.Redirect }),
                ActionStatus.Refused => BadRequest(new { ok = false, error = text, errors = ErrorShape.FromOutcome(result.Outcome!, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) }),   // SCRUM-380: the same field-error shape as the API (error stays for the scripts that read it)
                ActionStatus.StepUpRequired => StatusCode(428, new { ok = false, stepUp = true, options = result.StepUpOptionsJson, error = text }),   // SCRUM-595: run the security-key ceremony with these options, then post again with the answer
                ActionStatus.Forbidden => StatusCode(403, new { ok = false, error = text }),
                _ => NotFound(new { ok = false, error = (string?)null })
            };
        }
        switch (result.Status)
        {
            case ActionStatus.NotFound: return NotFound();
            case ActionStatus.Forbidden:
                TempData["Error"] = result.Outcome?.Reason?.Resolve(CultureInfo.CurrentUICulture);   // SCRUM-1383: the page that says "no access" shows which right is missing
                return Forbid();
            case ActionStatus.StepUpRequired:
            case ActionStatus.Refused:
                TempData["Error"] = result.Outcome!.Reason?.Resolve(CultureInfo.CurrentUICulture);
                break;
            default:
                if (result.Message is { IsEmpty: false } m) TempData["Message"] = m.Resolve(CultureInfo.CurrentUICulture);
                break;
        }
        // redirectBack: the page the form came from (a local returnUrl) wins over the fixed redirect, which is then the fallback; the error path goes there too
        var target = result.RedirectBack && !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : result.Redirect ?? returnUrl;
        return !string.IsNullOrEmpty(target) && Url.IsLocalUrl(target) ? LocalRedirect(target) : Redirect("~/");
    }

    private async Task<System.Text.Json.JsonElement?> ReadJsonAsync(CancellationToken ct)
    {
        try
        {
            using var limited = new MemoryStream();
            await Request.Body.CopyToAsync(limited, ct);
            if (limited.Length is 0 or > 65536) return null;
            limited.Position = 0;
            return (await System.Text.Json.JsonDocument.ParseAsync(limited, cancellationToken: ct)).RootElement.Clone();
        }
        catch (System.Text.Json.JsonException) { return null; }
    }
}

/// <summary>The values of an action posted as JSON: the scalars of the top-level object as text (objects and arrays are ignored, never flattened), at most 100 names.</summary>
public static class ActionValues
{
    public static Dictionary<string, string?> FromJson(System.Text.Json.JsonElement? body)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (body is not { ValueKind: System.Text.Json.JsonValueKind.Object } obj) return values;
        foreach (var p in obj.EnumerateObject().Take(100))
        {
            if (p.Name is "__RequestVerificationToken" or "returnUrl") continue;
            values[p.Name] = p.Value.ValueKind switch
            {
                System.Text.Json.JsonValueKind.String => p.Value.GetString(),
                System.Text.Json.JsonValueKind.Number => p.Value.GetRawText(),
                System.Text.Json.JsonValueKind.True => "true",
                System.Text.Json.JsonValueKind.False => "false",
                System.Text.Json.JsonValueKind.Null => null,
                _ => null
            };
            if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Array)
                values[p.Name] = string.Join(",", p.Value.EnumerateArray().Where(e => e.ValueKind is System.Text.Json.JsonValueKind.String or System.Text.Json.JsonValueKind.Number).Take(500).Select(e => e.ValueKind == System.Text.Json.JsonValueKind.String ? e.GetString() : e.GetRawText()));
            else if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object) values.Remove(p.Name);
        }
        return values;
    }
}

/// <summary>SCRUM-1250 (wave 2): the read of a form's <c>load.source</c>: the source is asked as its address asks it, each argument as the parameter <c>f.name</c>.</summary>
public static class FormSourceLoad
{
    /// <summary>The query of the source: an argument <c>param:name</c> takes the request's value, any other text is the value itself; a missing value leaves the parameter out.</summary>
    public static List<KeyValuePair<string, string?>> Query(IReadOnlyDictionary<string, string>? args, IReadOnlyDictionary<string, string?> given)
    {
        var query = new List<KeyValuePair<string, string?>>();
        foreach (var (name, from) in args ?? new Dictionary<string, string> { ["id"] = "param:id" })
        {
            var value = from.StartsWith("param:", StringComparison.Ordinal) ? given.GetValueOrDefault(from["param:".Length..]) : from;
            if (!string.IsNullOrWhiteSpace(value)) query.Add(new("f." + name, value));
        }
        return query;
    }

    public static Task<DataResult> ReadAsync(IServiceProvider services, string source, IReadOnlyDictionary<string, string>? args, IReadOnlyDictionary<string, string?> given, string culture,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
        => services.GetRequiredService<DataSourceExecutor>().QueryAsync(source, Query(args, given), culture, roles, userName, "core", ct);

    public static IEnumerable<KeyValuePair<string, object?>>? FirstRow(DataResult result) => result.Items is { Count: > 0 } items
        ? items[0] as IEnumerable<KeyValuePair<string, object?>> ?? (items[0] as System.Text.Json.Nodes.JsonObject)?.Select(p => new KeyValuePair<string, object?>(p.Key, p.Value is System.Text.Json.Nodes.JsonValue v ? v.ToString() : null))
        : null;
}
