using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Web.Controllers;

/// <summary>The one generic host of the form engine (ADR-0014): <c>/f/{key}</c> runs the pipeline for a form definition (resolve, authorize, hydrate),
/// evaluates its conditions (ADR-0015) and renders it with the form component; the post validates the values from the definition (both languages) and hands
/// the valid ones to the action definition named by the form. Nothing about a form lives in code: a changed definition is a changed form.</summary>
[Route("f/{key}")]
public sealed class FormHostController(DefinitionPipeline pipeline, ActionExecutor actions, ICurrentUserService currentUser, IAntiforgery antiforgery,
    IPemsComponentRenderer renderer, ILogger<FormHostController> log, FormLoader? records = null, PEMS.Application.Definitions.PipelineBudgets? budgets = null,
    OperationReader? reader = null, CodePages? pages = null) : Controller
{
    private static readonly JsonSerializerOptions Strict = new(PemsJson.Options);

    /// <summary>An edit form is a form whose action names an entity: <c>/f/{key}/{id}</c> loads the row (with the rights of the user) into the fields the
    /// action maps, and the post carries the id to the action.</summary>
    [HttpGet("{id?}")]
    public async Task<IActionResult> Index([FromRoute] string key, string? id, CancellationToken ct)
    {
        var loaded = await LoadAsync(key, id, ct);
        if (loaded.Early is not null) return loaded.Early;
        var start = new FormStartValues(HttpContext, loaded.Form!, loaded.Context, actions, records, reader);
        var status = await start.FillAsync(id, ct);
        if (status != DataStatus.Ok) return status == DataStatus.Forbidden ? Forbid() : NotFound();
        return await Show(key, await ChosenAsync(loaded, start.Values, ct), start.Values, new Dictionary<string, TranslatableText>(), []);
    }

    /// <summary>A searched field knows the options of its chosen values only.</summary>
    private async Task<Loaded> ChosenAsync(Loaded loaded, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
        => loaded.Form!.Fields.Where(f => f.Searched).ToList() is { Count: > 0 } searched
            ? loaded with { Options = await HttpContext.RequestServices.GetRequiredService<FormOptionsHydrator>()
                .ChosenAsync(loaded.Form.Id, searched, loaded.Request!, loaded.Options, values, ct) } : loaded;

    /// <summary>A choice the record holds already stays valid, although the field does not offer it any more (the field shows it as it is stored).</summary>
    private async Task<Loaded> StoredChoicesAsync(Loaded loaded, IReadOnlyDictionary<string, string?> posted, string? id, CancellationToken ct)
    {
        var unlisted = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var field in loaded.Form!.Fields.Where(f => f.Kind is FieldKind.Select or FieldKind.Radio or FieldKind.MultiSelect))
        {
            var offered = loaded.Options.GetValueOrDefault(field.Name) ?? field.Options ?? [];
            var missing = field.ChosenOf(posted.GetValueOrDefault(field.Name)).Where(v => offered.All(o => o.Value != v)).ToArray();
            if (offered.Count > 0 && missing.Length > 0) unlisted[field.Name] = missing;
        }
        if (unlisted.Count == 0) return loaded;
        var stored = await new FormStartValues(HttpContext, loaded.Form, loaded.Context, actions, records, reader).StoredAsync(id, ct);
        var options = new Dictionary<string, IReadOnlyList<FieldOption>>(loaded.Options, StringComparer.Ordinal);
        foreach (var field in loaded.Form.Fields.Where(f => unlisted.ContainsKey(f.Name)))
        {
            // what the field itself starts with is held too: the form of a part has its values there
            var held = field.ChosenOf(stored.GetValueOrDefault(field.Name)).Concat(field.ChosenOf(field.Default));
            options[field.Name] = [.. options.GetValueOrDefault(field.Name) ?? field.Options ?? [],
                .. unlisted[field.Name].Where(v => held.Contains(v)).Select(v => new FieldOption { Value = v, Label = v })];
        }
        return loaded with { Options = options };
    }

    // The slug comes from the address only ([FromRoute]); without it MVC takes a posted field named "key" first, and 17 shipped forms have one
    [HttpPost("{id?}")]
    // A file field of a form is checked by the file.upload action with the profile the definition names
    [PEMS.Web.Security.Uploads.DefinitionUploadPolicy]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit([FromRoute] string key, string? id, CancellationToken ct)
    {
        var loaded = await LoadAsync(key, id, ct);
        if (loaded.Early is not null) return loaded.Early;
        var form = loaded.Form!;
        var posted = Posted(form);
        // the choices a Select accepts are the ones the data source gave this user, so the post is checked against the form as it was shown
        loaded = await StoredChoicesAsync(await ChosenAsync(loaded, posted, ct), posted, id, ct);
        var shown = FormEngine.Effective(form, FormEngine.Evaluate(form, posted, loaded.Context), loaded.Options);
        var validation = FormEngine.Validate(shown, posted, loaded.Context);
        if (!validation.IsValid) return await Show(key, loaded, posted, validation.Errors, validation.FormErrors);

        // Only a button the definition names counts
        var chosenAction = Request.Form.TryGetValue("__submit", out var picked) ? form.SubmitActions?.FirstOrDefault(a => a.Key == picked.ToString()) : null;
        var chosen = chosenAction?.ActionKey;
        var actionKey = chosen ?? form.ActionKey;
        if (string.IsNullOrEmpty(actionKey))
            return await Show(key, loaded, posted, validation.Errors, [DefaultTexts.Text("form.noAction")]);
        var actionValues = FormEngine.ActionValues(form, validation.Values);   // a template picker only reopens the form
        var result = await actions.RunAsync(actionKey, ActionHostController.Invocation(Request, id is null ? actionValues
            : new Dictionary<string, string?>(actionValues) { ["id"] = id }, loaded.Context.Roles, loaded.Context.UserName), "core", ct);
        switch (result.Status)
        {
            case ActionStatus.Forbidden:
                TempData["Error"] = result.Outcome?.Reason?.Resolve(CultureInfo.CurrentUICulture);
                return Forbid();
            case ActionStatus.NotFound: log.LogWarning("Form definition {Key}: the action \"{Action}\" does not exist.", key, actionKey); return NotFound();
            case ActionStatus.StepUpRequired:
                // The same form comes back with the marker; pems-form-stepup.js runs the security-key ceremony and posts the form again with the answer
                return await Show(key, loaded, posted, new Dictionary<string, TranslatableText>(), [], stepUp: true);
            case ActionStatus.Refused:
                return await Show(key, loaded, posted, result.Outcome!.FieldErrors ?? new Dictionary<string, TranslatableText>(),
                    result.Outcome.FormError is { } fe ? [fe] : []);
        }
        if (result.Outcome?.Secret is { } secret) return await ShownOnceAsync(secret);
        if (result.Message is { IsEmpty: false } message) TempData["Message"] = message.Resolve(CultureInfo.CurrentUICulture);
        if (chosenAction is { Next: true })
            return LocalRedirect(Url.Content("~" + FormEngine.NextAddress(key,
            Request.Query.Select(q => new KeyValuePair<string, string?>(q.Key, q.Value.ToString())), chosenAction, validation.Values)));
        var target = result.Redirect;
        return target is not null && Url.IsLocalUrl(target) ? LocalRedirect(target) : RedirectToAction(nameof(Index), new { key, id });
    }

    /// <summary>The posted values of the fields the definition names; every other posted name is ignored.</summary>
    private Dictionary<string, string?> Posted(FormDefinition form)
    {
        var posted = form.Fields.ToDictionary(f => f.Name, f => Request.Form.TryGetValue(f.Name, out var v) ? v.ToString() : null, StringComparer.Ordinal);
        foreach (var f in form.Fields.Where(f => f.Kind == FieldKind.File))
            if (Request.HasFormContentType && Request.Form.Files.GetFile(f.Name) is { } uploaded) posted[f.Name] = uploaded.FileName;
        return posted;
    }

    private Task<ViewResult> ShownOnceAsync(ActionSecret secret)
    {
        Response.Headers.CacheControl = "no-store, no-cache";
        Response.Headers.Pragma = "no-cache";
        return pages!.ShowAsync(this, "values-shown-once", new CodePageData
        {
            Values = new Dictionary<string, string?> { ["title"] = secret.Title.Resolve(CultureInfo.CurrentUICulture),
                ["back"] = string.IsNullOrEmpty(secret.BackUrl) ? "no" : "yes" },
            Parts = new Dictionary<string, object> { ["values"] = new { note = secret.Note, items = secret.Items },
                ["back"] = new { label = secret.BackLabel, href = secret.BackUrl } }
        });
    }

    private sealed record Loaded(IActionResult? Early, FormDefinition? Form, FormRequestContext Context,
        IReadOnlyDictionary<string, IReadOnlyList<FieldOption>> Options, string? Title, PipelineRequest? Request = null);

    private async Task<Loaded> LoadAsync(string key, string? id, CancellationToken ct)
    {
        var context = new FormRequestContext(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, key, User.Roles(), currentUser.UserName);
        if (!HostRequests.IsKey(key)) return new Loaded(NotFound(), null, context, new Dictionary<string, IReadOnlyList<FieldOption>>(), null);

        var requestValues = Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.Ordinal);
        if (id is not null) requestValues["id"] = id;
        var request = new PipelineRequest("form", key, "core", context.Culture, context.Roles, context.UserName, requestValues);
        var result = await pipeline.RunAsync(request, ct);
        if (result.Status == PipelineStatus.NotFound) return new Loaded(NotFound(), null, context, new Dictionary<string, IReadOnlyList<FieldOption>>(), null);
        if (result.Status == PipelineStatus.Forbidden) return new Loaded(Forbid(), null, context, new Dictionary<string, IReadOnlyList<FieldOption>>(), null);

        HostDiagnostics.Report(log, HttpContext.TraceIdentifier, "form", key, result.Timings, result.Counts, budgets);
        var form = result.Resolved!.Payload.Deserialize<FormDefinition>(Strict)!;
        var options = result.Resolved.Hydrated.TryGetValue(FormOptionsHydrator.OptionsKey, out var o)
            && o is IReadOnlyDictionary<string, IReadOnlyList<FieldOption>> map ? map : new Dictionary<string, IReadOnlyList<FieldOption>>();
        if (result.Resolved.Hydrated.TryGetValue(FormOptionsHydrator.ProblemsKey, out var p) && p is IEnumerable<string> problems)
            foreach (var problem in problems) log.LogWarning("Form definition {Key}: {Problem}", key, problem);
        // A form with modes has one title per mode (the payload's, after the mode was applied); the definition's own title names the form in the store
        var title = result.Resolved.Hydrated.ContainsKey(FormModes.Property) ? (form.PageTitle ?? form.Title).Resolve(CultureInfo.CurrentUICulture)
            : PageRenderer.TitleOf(result.Resolved.Source.TitleJson, CultureInfo.CurrentUICulture);
        var query = id is null || Request.Query.ContainsKey("id") ? Request.QueryString : Request.QueryString.Add("id", id);
        var fields = form.Fields.Select(f => f.Searched ? f with { SearchUrl = Url.Content($"~/f/{key}/options/{f.Name}") + query } : f).ToList();
        return new Loaded(null, form with { Id = key, Action = Url.Action(nameof(Submit), new { key, id })! + Request.QueryString.Value, Fields = fields },
            context, options, title, request);
    }

    private async Task<IActionResult> Show(string key, Loaded loaded, IReadOnlyDictionary<string, string?> values,
        IReadOnlyDictionary<string, TranslatableText> errors, IReadOnlyList<TranslatableText> formErrors, bool stepUp = false)
    {
        var conditions = FormEngine.Evaluate(loaded.Form!, values, loaded.Context);
        var shown = FormEngine.WithLinks(FormEngine.Effective(loaded.Form!, conditions, loaded.Options), values, loaded.Context);
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        var hidden = conditions.Where(c => !c.Value.Visible).Select(c => c.Key).ToList();
        // The error of a field nobody sees is said above the form; without a value the address did not give the record
        formErrors = [.. formErrors, .. shown.Fields.Where(field => field.Hidden && errors.ContainsKey(field.Name))
            .Select(field => string.IsNullOrWhiteSpace(values.GetValueOrDefault(field.Name)) ? RefusalTexts.Missing : errors[field.Name]).Distinct()];
        var state = new FormState { Values = values, Errors = errors, Hidden = hidden, FormErrors = formErrors };
        var html = await renderer.RenderAsync("form", new Dictionary<string, object?> { ["Definition"] = shown, ["State"] = state,
            ["RequestToken"] = tokens.RequestToken, ["RequestTokenName"] = tokens.FormFieldName
            ?? "__RequestVerificationToken", ["RulesJson"] = RulesOf(key, loaded, shown) }, CultureInfo.CurrentUICulture);
        ViewData["Title"] = loaded.Title ?? key;
        if (shown.Fields.Any(f => f.Written("x") is null) && shown.ActionKey is { } action && await actions.AsksKeyAsync(action)) ViewData["StepUp"] = "first";
        else if (stepUp) ViewData["StepUp"] = "now";
        return View("~/Views/PageHost/Index.cshtml", new RenderedPage(html, loaded.Title, []));
    }

    private static readonly JsonSerializerOptions RulesJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private static string RulesOf(string key, Loaded loaded, FormDefinition shown) => JsonSerializer.Serialize(new
    {
        user = new { name = loaded.Context.UserName, roles = loaded.Context.Roles },
        request = new { culture = loaded.Context.Culture, key },
        fields = shown.Fields.Select(f => new { name = f.Name, kind = f.Kind.ToString().ToLowerInvariant(), visible = f.Visible,
            requiredWhen = f.RequiredWhen, readOnlyWhen = f.ReadOnlyWhen, required = loaded.Form!.Fields.First(x => x.Name == f.Name).Required,
            readOnly = loaded.Form.Fields.First(x => x.Name == f.Name).ReadOnly })
    }, RulesJson);
}
