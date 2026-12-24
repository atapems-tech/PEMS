using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-437 (#437, ADR-0014): data sources and actions as definitions. A data source says where a list of choices comes from (inline items, or a registered provider by key); an action says what happens
// when a form is submitted or a button is pressed (a registered handler by key, who may run it, what the user is told, where to go next). JSON names the provider or the handler; the code behind
// them is registered in the host, so a definition can never run code that is not reviewed, and an unknown name is refused when the definition is loaded.

/// <summary>What a data source provider is asked: the signed-in user and the language, plus the parameters of the definition.</summary>
public sealed record DataSourceRequest(string Culture, IReadOnlyCollection<string> Roles, string? UserName, IReadOnlyDictionary<string, string?> Parameters, IReadOnlyDictionary<string, string?>? Query = null);

/// <summary>A registered source of choices (departments, equipment statuses ...). Reads through the REST-level services with the same rights as the rest of the product.</summary>
public interface IDataSourceProvider
{
    string Key { get; }
    /// <summary>Roles that may read it; null = any signed-in user (the data source definition may still name a permission).</summary>
    IReadOnlyCollection<string>? AllowedRoles { get; }
    Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct);
    /// <summary>Checks the <c>parameters</c> of a data source definition that names this provider; refused at load.</summary>
    IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters) => [];
    /// <summary>SCRUM-574: seconds the options may be shared by the users of one permission set (the roles); 0 = never cached. Opt in only when the options do not depend on the user beyond the roles (no row-level rule, no "my items").</summary>
    int CacheSeconds => 0;
}

/// <summary>The values an action works on and who runs it.</summary>
public sealed record ActionInvocation(IReadOnlyDictionary<string, string?> Values, string Culture, IReadOnlyCollection<string> Roles, string? UserName, JsonObject? Parameters = null, string? IpAddress = null, string? UserAgent = null,
    IReadOnlyList<UploadedFile>? Files = null);

/// <summary>One value of a secret page: its label and the value (shown once, never stored).</summary>
public sealed record SecretItem(TranslatableText Label, string Value);

/// <summary>SCRUM-816: the page shown once after an action that produced a secret.</summary>
public sealed record ActionSecret(TranslatableText Title, TranslatableText? Note, IReadOnlyList<SecretItem> Items, string? BackUrl, TranslatableText BackLabel);

public static class SecretTexts
{
    public static readonly TranslatableText Copy = TranslatableText.Of(("en", "Copy"), ("fa", "کپی"));
    public static readonly TranslatableText Copied = TranslatableText.Of(("en", "Copied"), ("fa", "کپی شد"));
    public static readonly TranslatableText Print = TranslatableText.Of(("en", "Print"), ("fa", "چاپ"));
}

/// <summary>What an action did. A refused action says why per field or for the form as a whole; a text is always in both languages.</summary>
public sealed record ActionOutcome(bool Ok, TranslatableText? Message = null, IReadOnlyDictionary<string, TranslatableText>? FieldErrors = null, TranslatableText? FormError = null, string? Redirect = null,
    IReadOnlyDictionary<string, string?>? Returned = null, FileResult? File = null, ActionSecret? Secret = null)
{
    /// <summary>SCRUM-816: the action produced a value to show once (a temporary password); the host answers with a no-store page, no redirect, no TempData.</summary>
    public static ActionOutcome Revealed(ActionSecret secret) => new(true, null, null, null, null, null, null, secret);

    /// <summary>SCRUM-615: the action produced a file for the user to download; the host sends it instead of redirecting.</summary>
    public static ActionOutcome Download(FileResult file, TranslatableText? message = null) => new(true, message, null, null, null, null, file);

    /// <summary>SCRUM-594: <paramref name="returned"/> are values the action produced (the id of a new row): later steps and the {name} placeholders of the redirect can use them.</summary>
    public static ActionOutcome Done(TranslatableText? message = null, string? redirect = null, IReadOnlyDictionary<string, string?>? returned = null) => new(true, message, null, null, redirect, returned);
    public static ActionOutcome Refused(TranslatableText formError) => new(false, null, null, formError);
    public static ActionOutcome Refused(string field, TranslatableText error) => new(false, null, new Dictionary<string, TranslatableText> { [field] = error });

    /// <summary>SCRUM-1383: every refusal at once: the texts of one field together at the field, those without a field for the form; null when there is none.</summary>
    public static ActionOutcome? RefusedAll(IEnumerable<(string? Field, TranslatableText Text)> refusals)
    {
        var told = refusals.ToList();
        if (told.Count == 0) return null;
        var fields = told.Where(r => r.Field is not null).GroupBy(r => r.Field!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => RefusalTexts.Join(g.Select(r => r.Text))!, StringComparer.Ordinal);
        return new(false, null, fields.Count == 0 ? null : fields, RefusalTexts.Join(told.Where(r => r.Field is null).Select(r => r.Text)));
    }

    /// <summary>SCRUM-1383: two refusals as one; the other one when one is null.</summary>
    public static ActionOutcome? Both(ActionOutcome? first, ActionOutcome? second)
        => first is null || second is null ? first ?? second : RefusedAll(first.Refusals.Concat(second.Refusals));

    private IEnumerable<(string? Field, TranslatableText Text)> Refusals
    {
        get
        {
            foreach (var (field, text) in FieldErrors ?? new Dictionary<string, TranslatableText>()) yield return (field, text);
            if (FormError is not null) yield return (null, FormError);
        }
    }

    /// <summary>SCRUM-1383: every text of a refusal as one, for a caller that shows no fields; null when there is none.</summary>
    public TranslatableText? Reason => RefusalTexts.Join([FormError, .. FieldErrors?.Values ?? []]);
}

/// <summary>The rows a grid or a view asks of a data source (SCRUM-437): the standard grid query (paging, sorting, filters, quick search) already parsed, and who asks.
/// SCRUM-1302 (A13): <paramref name="Query"/> holds the request's own query values, for a provider that reads a value the grid query does not name (the parent of a tree level); null when none.</summary>
public sealed record GridDataRequest(PEMS.Application.Grids.GridRequest Grid, string Culture, IReadOnlyCollection<string> Roles, string? UserName, IReadOnlyDictionary<string, string?> Parameters,
    IReadOnlyDictionary<string, string?>? Query = null);

/// <summary>A registered source of grid rows: reads through the product's services with the rights of the user (row-level rules included) and answers with items and the total.</summary>
public interface IGridDataProvider
{
    string Key { get; }
    /// <summary>Roles that may read it; null = any signed-in user (the data source definition may still name a permission).</summary>
    IReadOnlyCollection<string>? AllowedRoles { get; }
    /// <summary>Items are anonymous or typed rows; they are written as JSON with the MVC defaults (camel case).</summary>
    Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct);
    /// <summary>Checks the <c>parameters</c> of a data source definition that names this provider; refused at load.</summary>
    IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters) => [];
}

/// <summary>A registered action: the code a stored action definition may name.</summary>
public interface IActionHandler
{
    string Key { get; }
    /// <summary>Roles that may run it; null = any signed-in user (the action definition may still name a permission).</summary>
    IReadOnlyCollection<string>? AllowedRoles { get; }
    Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct);
    /// <summary>Checks the <c>parameters</c> object of an action definition that names this handler (what the handler needs besides the posted values); refused at load.</summary>
    IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters) => [];
}

/// <summary>
/// SCRUM-1283: the access decision a handler or provider takes in its own body, beyond <c>AllowedRoles</c> and the definition's permission: the rights of the record type, model, entity or operation
/// its definition names. The handler's run asks this same decision first (one method, called by the run and by <see cref="MayAsync"/>), so a caller that asks it gets the runtime's own answer.
/// It reads definitions and grants only, never a row. <typeparamref name="TRequest"/> is what the run gets: <see cref="ActionInvocation"/> (with the definition's parameters),
/// <see cref="GridDataRequest"/> or <see cref="DataSourceRequest"/>.
/// </summary>
public interface IAccessGate<in TRequest>
{
    /// <summary>False when the run would refuse this caller for their rights; true otherwise (a definition that is not set up is refused for another reason, not this one).</summary>
    Task<bool> MayAsync(TRequest request, CancellationToken ct);
}

/// <summary>SCRUM-1283: what a gate decided before a run: go on, refuse because the caller lacks the right (<see cref="Denied"/>), or refuse for another reason (the definition is not set up).</summary>
public sealed record GateResult(ActionOutcome? Refusal, bool Denied)
{
    public static readonly GateResult Pass = new(null, false);
    public static GateResult Deny(ActionOutcome refusal) => new(refusal, true);
    public static GateResult Stop(ActionOutcome refusal) => new(refusal, false);
    public bool Passed => Refusal is null;
}

/// <summary><see cref="StepUpRequired"/> (SCRUM-595): the action needs a security-key confirmation first; <see cref="ActionResult.StepUpOptionsJson"/> is the challenge to run in the browser.</summary>
public enum ActionStatus { Ok, NotFound, Forbidden, Refused, StepUpRequired }

/// <summary>SCRUM-1283: what <see cref="ActionExecutor.AccessAsync"/> decided: <see cref="Forbidden"/> by the executor (permission, handler roles), <see cref="Denied"/> by the handler's gate.</summary>
public enum ActionAccess { Allowed, NotFound, Forbidden, Denied }

public sealed record ActionResult(ActionStatus Status, ActionOutcome? Outcome, TranslatableText? Message, string? Redirect, string? StepUpOptionsJson = null, bool RedirectBack = false);

/// <summary>The data source definition kind: <c>{ "kind": "static", "items": [...] }</c> or <c>{ "kind": "provider", "provider": "departments", "parameters": {...}, "permission": "Module.Action" }</c>.</summary>
public sealed class DataSourceDefinitionKind(IEnumerable<IDataSourceProvider> providers, IEnumerable<IGridDataProvider>? grids = null) : IDefinitionKind
{
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("source");
    private readonly Dictionary<string, IDataSourceProvider> _providers = providers.ToDictionary(p => p.Key, StringComparer.Ordinal);
    private readonly Dictionary<string, IGridDataProvider> _grids = (grids ?? []).ToDictionary(p => p.Key, StringComparer.Ordinal);

    public string Key => "data-source";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A data source is an object.")];
        foreach (var p in root) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a data source."));
        DefinitionRoles.Check(root, errors);
        var kind = Str(root["kind"]);
        if (kind != "grid" && root[OpenedAction.Property] is not null) errors.Add(new("/opened", "overlap", "Def_Err_Overlap", "Only a grid data source has opened."));   // SCRUM-1082
        switch (kind)
        {
            case "static":
                if (root["items"] is not JsonArray items || items.Count == 0) { errors.Add(new("/items", "required", "Def_Err_Required", "A static data source needs items.")); break; }
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < items.Count; i++)
                {
                    var value = items[i] is JsonObject o ? Str(o["value"]) : null;
                    if (string.IsNullOrEmpty(value)) errors.Add(new($"/items/{i}/value", "required", "Def_Err_Required", "An item needs a value."));
                    else if (!seen.Add(value)) errors.Add(new($"/items/{i}/value", "duplicate", "Def_Err_Duplicate", $"The value '{value}' is used twice."));
                    if (items[i] is JsonObject lo) CheckLabel(lo["label"], $"/items/{i}/label", errors);
                }
                if (root["provider"] is not null) errors.Add(new("/provider", "overlap", "Def_Err_Overlap", "A static data source has no provider."));
                break;
            case "provider":
                var provider = Str(root["provider"]);
                if (string.IsNullOrEmpty(provider)) errors.Add(new("/provider", "required", "Def_Err_Required", "A provider data source needs a provider key."));
                else if (!_providers.TryGetValue(provider, out var registered)) errors.Add(new("/provider", "unknown-provider", "Def_Err_UnknownProvider", $"'{provider}' is not a registered data source provider."));
                else errors.AddRange(registered.ValidateParameters(root["parameters"] as JsonObject).Select(e => e with { Pointer = "/parameters" + e.Pointer }));
                if (root["items"] is not null) errors.Add(new("/items", "overlap", "Def_Err_Overlap", "A provider data source has no inline items."));
                break;
            case "grid":
                var gridProvider = Str(root["provider"]);
                if (string.IsNullOrEmpty(gridProvider)) errors.Add(new("/provider", "required", "Def_Err_Required", "A grid data source needs a provider key."));
                else if (!_grids.TryGetValue(gridProvider, out var registeredGrid)) errors.Add(new("/provider", "unknown-provider", "Def_Err_UnknownProvider", $"'{gridProvider}' is not a registered grid data provider."));
                else errors.AddRange(registeredGrid.ValidateParameters(root["parameters"] as JsonObject).Select(e => e with { Pointer = "/parameters" + e.Pointer }));
                if (root["items"] is not null) errors.Add(new("/items", "overlap", "Def_Err_Overlap", "A grid data source has no inline items."));
                if (root[OpenedAction.Property] is { } opened && string.IsNullOrEmpty(Str(opened))) errors.Add(new("/opened", "wrong-type", "Def_Err_Type", "opened is the key of an action."));   // SCRUM-1082
                break;
            default:
                errors.Add(new("/kind", "unknown-kind", "Def_Err_Kind", "kind is static, provider or grid."));
                break;
        }
        return errors;
    }

    internal static void CheckLabel(JsonNode? label, string at, List<DefinitionFieldError> errors)
    {
        try
        {
            var text = label?.Deserialize<TranslatableText>(PemsJson.Options);
            if (text is null || text.MissingLanguages(["fa", "en"]).Count > 0) errors.Add(new(at, "missing-translation", "Def_Err_Translation", "A text needs both fa and en."));
        }
        catch (JsonException) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A text is an object with fa and en.")); }
    }

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? (string?)v : null;

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}

/// <summary>The action definition kind: <c>{ "kind": "handler", "handler": "department.create", "permission": "Module.Action", "success": {fa,en}, "redirect": "/Department" }</c>.</summary>
public sealed class ActionDefinitionKind(IEnumerable<IActionHandler> handlers) : IDefinitionKind
{
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action");
    private readonly Dictionary<string, IActionHandler> _handlers = handlers.ToDictionary(h => h.Key, StringComparer.Ordinal);

    public string Key => "action";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "An action is an object.")];
        foreach (var p in root) if (!Allowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of an action."));
        DefinitionRoles.Check(root, errors);
        var kind = DataSourceDefinitionKind.Str(root["kind"]);
        var handler = DataSourceDefinitionKind.Str(root["handler"]);
        if (kind == ActionConventions.Kind) ValidateOverride(root, errors);   // SCRUM-1236: only what differs from the conventional action of the key
        else if (kind != "handler") errors.Add(new("/kind", "unknown-kind", "Def_Err_Kind", "kind is handler, or convention for the standard action of a record type."));
        else if (string.IsNullOrEmpty(handler)) errors.Add(new("/handler", "required", "Def_Err_Required", "An action needs a handler key."));
        else if (!_handlers.TryGetValue(handler, out var registered)) errors.Add(new("/handler", "unknown-handler", "Def_Err_UnknownHandler", $"'{handler}' is not a registered action handler."));
        else
        {
            if (root["parameters"] is not null and not JsonObject) errors.Add(new("/parameters", "wrong-type", "Def_Err_Type", "parameters is an object."));
            else errors.AddRange(registered.ValidateParameters(root["parameters"] as JsonObject).Select(e => e with { Pointer = "/parameters" + e.Pointer }));
        }
        if (root["stepUp"] is { } stepUp)
        {
            if (stepUp is not JsonObject su) errors.Add(new("/stepUp", "wrong-type", "Def_Err_Type", "stepUp is an object: { resource, action }."));
            else
            {
                foreach (var p in su) if (!CatalogInputs.Of("action.stepUp").Contains(p.Key)) errors.Add(new("/stepUp/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a stepUp setting (resource, action)."));
                if (string.IsNullOrWhiteSpace(DataSourceDefinitionKind.Str(su["resource"])) || string.IsNullOrWhiteSpace(DataSourceDefinitionKind.Str(su["action"])))
                    errors.Add(new("/stepUp", "required", "Def_Err_Required", "stepUp names the resource and the action that are audited when the confirmation is refused (for example Permit and Close)."));
            }
        }
        if (root["success"] is { } success) DataSourceDefinitionKind.CheckLabel(success, "/success", errors);
        if (root["confirm"] is { } confirm) DataSourceDefinitionKind.CheckLabel(confirm, "/confirm", errors);
        if (root["redirectBack"] is { } back && !(back is JsonValue bv && bv.TryGetValue<bool>(out _))) errors.Add(new("/redirectBack", "wrong-type", "Def_Err_Type", "redirectBack is true or false: go back to the local address the form posted as returnUrl (else to redirect)."));
        var redirect = DataSourceDefinitionKind.Str(root["redirect"]);
        if (redirect is not null && (!redirect.StartsWith('/') || redirect.StartsWith("//") || redirect.Contains('\\'))) errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect is a path of this site (starts with one /)."));
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];

    /// <summary>
    /// SCRUM-1236: an override of a conventional action names no handler (the key's verb names it) and no record type (the key names it); its parameters are checked as the record handlers check
    /// theirs (names, required, defaults, unique, deny, deactivate, field), with no map required. That the key is conventional and its record type exists is checked when it runs.
    /// </summary>
    private void ValidateOverride(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root.ContainsKey("handler")) errors.Add(new("/handler", "unknown-property", "Def_Err_UnknownProperty", "An action of kind convention takes its handler from the verb of its key."));
        if (root["parameters"] is null) return;
        if (root["parameters"] is not JsonObject parameters) { errors.Add(new("/parameters", "wrong-type", "Def_Err_Type", "parameters is an object.")); return; }
        if (parameters.ContainsKey("recordType")) errors.Add(new("/parameters/recordType", "unknown-property", "Def_Err_UnknownProperty", "An action of kind convention takes its record type from its key."));
        if (!_handlers.TryGetValue("record.delete", out var check)) return;   // the record handlers are not registered (a test host): only the shape above
        var copy = (JsonObject)parameters.DeepClone();
        copy["recordType"] = "convention";   // any valid key: the base check needs one; the real one is the key's
        errors.AddRange(check.ValidateParameters(copy).Select(e => e with { Pointer = "/parameters" + e.Pointer }));
        if (parameters["field"] is { } f && !System.Text.RegularExpressions.Regex.IsMatch(DataSourceDefinitionKind.Str(f) ?? "", "^[a-zA-Z][a-zA-Z0-9]*$"))
            errors.Add(new("/parameters/field", "invalid-name", "Def_Err_Key", "field is a bool field (isActive when omitted)."));
    }

    /// <summary>SCRUM-1236: the shipper may retire a System action that is no longer shipped when the convention of its key says the same (a record action of the key's verb and record type).</summary>
    public bool SupersededByConvention(string key, string payloadJson)
        => JsonNode.Parse(payloadJson) is JsonObject root && ActionConventions.IsRecordActionOfKey(key, root);
}

/// <summary>
/// Runs a stored action: resolve the definition, authorize (the definition's permission and the handler's roles), confirm with a security key when the definition declares <c>stepUp</c> (SCRUM-595),
/// run the handler, return what to tell the user and where to go. A redirect may use <c>{name}</c>: a value the handler returned (SCRUM-594), else a value of the request.
/// </summary>
public sealed class ActionExecutor(IDefinitionStore store, IDefinitionAccess access, IEnumerable<IActionHandler> handlers, IStepUpVerifier? stepUp = null, ActionConventions? conventions = null)
{
    private readonly Dictionary<string, IActionHandler> _handlers = handlers.ToDictionary(h => h.Key, StringComparer.Ordinal);
    private readonly ActionConventions _conventions = conventions ?? new ActionConventions(store);

    /// <summary>SCRUM-1236: the action of a key as it runs: the stored one, or the conventional one of a record type with the stored override merged over it; null when there is none.</summary>
    public async Task<JsonObject?> ResolveAsync(string key, string appKey = "core", CancellationToken ct = default)
    {
        var published = await store.GetPublishedAsync("action", key, appKey, ct);
        return await _conventions.ResolveAsync(key, published is null ? null : JsonNode.Parse(published.PayloadJson) as JsonObject, appKey, ct);
    }

    /// <summary>The <c>parameters</c> of a published action (null when there is none): an edit form uses them to know which row to load and how its fields map to the row.</summary>
    public async Task<JsonObject?> ParametersAsync(string key, string appKey = "core", CancellationToken ct = default)
        => (await ResolveAsync(key, appKey, ct))?["parameters"] as JsonObject;

    /// <summary>SCRUM-1283: the executor's own decision before a run: the definition's permission (with its grants) and the handler's roles. <see cref="RunAsync"/> asks it.</summary>
    private async Task<bool> AllowedAsync(string key, JsonObject root, IActionHandler handler, IReadOnlyCollection<string> roles, CancellationToken ct)
        => await access.CanOpenAsync("action", key, DataSourceDefinitionKind.Str(root["permission"]), roles, ct)
            && DefinitionRoles.Allow(root, roles)
            && (handler.AllowedRoles is null || handler.AllowedRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)));

    /// <summary>SCRUM-1383: the text of a forbidden action: the right the user lacks, when it is the definition's permission.</summary>
    private async Task<TranslatableText> ForbiddenAsync(string key, JsonObject root, IReadOnlyCollection<string> roles, CancellationToken ct)
        => DataSourceDefinitionKind.Str(root["permission"]) is { } permission && permission.LastIndexOf('.') is > 0 and var dot && !await access.CanOpenAsync("action", key, permission, roles, ct)
            ? TranslatableText.Of(("en", $"Your role does not have the right «{permission[(dot + 1)..]}» of the module «{permission[..dot]}»."), ("fa", $"نقش کاربر اجازه‌ی «{permission[(dot + 1)..]}» روی ماژول «{permission[..dot]}» را ندارد."))
            : TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید."));

    /// <summary>
    /// SCRUM-1283: whether <paramref name="invocation"/> may run the action, as <see cref="RunAsync"/> decides it before anything is written: not found, forbidden by the executor
    /// (<see cref="AllowedAsync"/>), refused by the handler's own gate (<see cref="IAccessGate{TRequest}"/>, the check its run makes first), else allowed (<see cref="ActionAccess.Allowed"/>; a step-up
    /// or a refusal of the values may still follow).
    /// </summary>
    public async Task<ActionAccess> AccessAsync(string key, ActionInvocation invocation, string appKey = "core", CancellationToken ct = default)
    {
        var root = await ResolveAsync(key, appKey, ct);
        if (root is null || DataSourceDefinitionKind.Str(root["handler"]) is not { } handlerKey || !_handlers.TryGetValue(handlerKey, out var handler)) return ActionAccess.NotFound;
        if (!await AllowedAsync(key, root, handler, invocation.Roles, ct)) return ActionAccess.Forbidden;
        if (handler is IAccessGate<ActionInvocation> gate && !await gate.MayAsync(invocation with { Parameters = root["parameters"] as JsonObject }, ct)) return ActionAccess.Denied;
        return ActionAccess.Allowed;
    }

    public async Task<ActionResult> RunAsync(string key, ActionInvocation invocation, string appKey = "core", CancellationToken ct = default)
    {
        var root = await ResolveAsync(key, appKey, ct);
        if (root is null) return new ActionResult(ActionStatus.NotFound, null, null, null);
        var handlerKey = DataSourceDefinitionKind.Str(root["handler"]);
        if (handlerKey is null || !_handlers.TryGetValue(handlerKey, out var handler)) return new ActionResult(ActionStatus.NotFound, null, null, null);

        if (!await AllowedAsync(key, root, handler, invocation.Roles, ct)) return new ActionResult(ActionStatus.Forbidden, ActionOutcome.Refused(await ForbiddenAsync(key, root, invocation.Roles, ct)), null, null);

        if (root["stepUp"] is JsonObject su)
        {
            var refused = ActionOutcome.Refused(TranslatableText.Of(("en", "Confirm with your security key to continue."), ("fa", "برای ادامه با کلید امنیتی خود تأیید کنید.")));
            if (stepUp is null) return new ActionResult(ActionStatus.Refused, refused, null, null);      // a definition that needs a confirmation never runs without a verifier
            var check = await stepUp.VerifyAsync(new StepUpRequest(invocation.UserName, DataSourceDefinitionKind.Str(su["resource"]) ?? "", DataSourceDefinitionKind.Str(su["action"]) ?? "",
                invocation.Values.GetValueOrDefault("webAuthnAssertionJson"), invocation.Values.GetValueOrDefault("webAuthnOptionsJson"), invocation.IpAddress), ct);
            if (check.Status == StepUpStatus.Challenge) return new ActionResult(ActionStatus.StepUpRequired, refused, null, null, check.OptionsJson);
            if (check.Status == StepUpStatus.Denied)
                return new ActionResult(ActionStatus.Refused, ActionOutcome.Refused(TranslatableText.Of(("en", "The security key confirmation was refused."), ("fa", "تأیید با کلید امنیتی پذیرفته نشد."))), null, null);
        }

        var outcome = await WriteConflicts.GuardAsync(() => handler.ExecuteAsync(invocation with { Parameters = root["parameters"] as JsonObject }, ct));   // SCRUM-1090: a write that lost to a unique index is a refusal, not an error page
        if (!outcome.Ok)
        {
            // an error brings the user back to the address the action goes to, when every {name} of it is a value that was posted (the page the form came from), not to the home page
            var errorTarget = DataSourceDefinitionKind.Str(root["redirect"]);
            var resolvable = errorTarget is not null;
            if (errorTarget is not null)
                errorTarget = System.Text.RegularExpressions.Regex.Replace(errorTarget, @"\{([\w.]+)\}", m =>
                {
                    var v = invocation.Values.GetValueOrDefault(m.Groups[1].Value);
                    if (string.IsNullOrEmpty(v)) resolvable = false;
                    return Uri.EscapeDataString(v ?? "");
                });
            return new ActionResult(ActionStatus.Refused, outcome, null, resolvable ? errorTarget : null);
        }
        var success = root["success"]?.Deserialize<TranslatableText>(PemsJson.Options);
        var redirect = outcome.Redirect ?? DataSourceDefinitionKind.Str(root["redirect"]);
        // {name} in a redirect is a value the action returned (the id it created, {step.id} of action.steps) or a value of the request (the id of the record it ran on), so "to the new record" is data, not code
        if (redirect is not null)
            redirect = System.Text.RegularExpressions.Regex.Replace(redirect, @"\{([\w.]+)\}", m =>
            {
                var name = m.Groups[1].Value;
                var v = outcome.Returned is not null && outcome.Returned.TryGetValue(name, out var r) ? r : invocation.Values.GetValueOrDefault(name);
                return Uri.EscapeDataString(v ?? "");
            });
        return new ActionResult(ActionStatus.Ok, outcome, outcome.Message ?? success, redirect, null, root["redirectBack"] is JsonValue back && back.TryGetValue<bool>(out var goBack) && goBack);
    }
}

/// <summary>
/// The hydrate stage for forms: a field with <c>optionsFrom</c> gets its options from the data source definition of that key, read with the rights of the user. A source the user may not read, or that
/// does not exist, gives no options and a problem the host logs; the form is never filled with data the user may not see.
/// </summary>
public sealed class FormOptionsHydrator(IDefinitionStore store, IDefinitionAccess access, IEnumerable<IDataSourceProvider> providers, HydrationCache? cache = null) : IDefinitionHydrator
{
    public const string OptionsKey = "options";
    public const string ProblemsKey = "problems";
    private readonly Dictionary<string, IDataSourceProvider> _providers = providers.ToDictionary(p => p.Key, StringComparer.Ordinal);

    public int Order => 100;

    public async Task HydrateAsync(ResolvedDefinition definition, PipelineRequest request, CancellationToken ct = default)
    {
        if (definition.Source.Kind != "form" || definition.Payload["fields"] is not JsonArray fields) return;
        var options = new Dictionary<string, IReadOnlyList<FieldOption>>(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var field in fields.OfType<JsonObject>())
        {
            var name = DataSourceDefinitionKind.Str(field["name"]);
            var from = DataSourceDefinitionKind.Str(field["optionsFrom"]);
            // SCRUM-1250 (model basis, E3): optionsSource is the same source written in the field, named after the form and the field
            var inline = field["optionsSource"] as JsonObject;
            if (name is null || (from is null && inline is null)) continue;
            var list = await LoadAsync(from ?? InlineKey(definition.Source.Key, name), request, QueryOf(field, request), problems, ct, inline);
            options[name] = list;
        }
        definition.Hydrated[OptionsKey] = options;
        definition.Hydrated[ProblemsKey] = problems;
        definition.Counts["optionLists"] = options.Count;
        definition.Counts["options"] = options.Values.Sum(o => o.Count);
        if (cache is not null) { definition.Counts["cacheHits"] = (int)cache.Hits; definition.Counts["cacheMisses"] = (int)cache.Misses; }   // running totals, SCRUM-574
    }

    /// <summary>The key an inline source of options is logged and cached under: the form and the field.</summary>
    public static string InlineKey(string form, string field) => "inline:" + form + ":" + field;

    /// <summary>SCRUM-820: the values the field's optionsArgs name, taken from the request (the query of the form address); nothing else of the request reaches the source.</summary>
    private static Dictionary<string, string?> QueryOf(JsonObject field, PipelineRequest request)
    {
        var query = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (field["optionsArgs"] is not JsonObject map) return query;
        foreach (var (argument, requestName) in map)
            if (DataSourceDefinitionKind.Str(requestName) is { } from && request.Parameters is not null && request.Parameters.TryGetValue(from, out var value) && !string.IsNullOrWhiteSpace(value)) query[argument] = value;
        return query;
    }

    /// <summary>
    /// SCRUM-1283: the hydrator's own decision about a data source of options, before anything is read (<see cref="LoadAsync"/> follows it): missing, not readable for the user (its permission
    /// with its grants), not a list of options, no registered provider, or a provider whose roles the user lacks; else the source and its provider (null for a static list).
    /// </summary>
    private async Task<(OptionsAccess Access, PublishedDefinition? Published, JsonObject? Root, IDataSourceProvider? Provider)> DecideAsync(string key, PipelineRequest request, CancellationToken ct, JsonObject? inline = null)
    {
        // an inline source (a field's optionsSource) is the payload itself; its cache key holds the hash of that payload
        var published = inline is null ? await store.GetPublishedAsync("data-source", key, request.AppKey, ct)
            : new PublishedDefinition("data-source", key, request.AppKey, 1, inline.ToJsonString(), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(inline.ToJsonString()))));
        if (published is null) return (OptionsAccess.Missing, null, null, null);
        var root = (JsonObject)JsonNode.Parse(published.PayloadJson)!;
        if (!await access.CanOpenAsync("data-source", key, DataSourceDefinitionKind.Str(root["permission"]), request.Roles, ct) || !DefinitionRoles.Allow(root, request.Roles)) return (OptionsAccess.Forbidden, published, root, null);
        if (DataSourceDefinitionKind.Str(root["kind"]) == "grid") return (OptionsAccess.NotOptions, published, root, null);
        if (DataSourceDefinitionKind.Str(root["kind"]) == "static") return (OptionsAccess.Allowed, published, root, null);
        var providerKey = DataSourceDefinitionKind.Str(root["provider"]);
        if (providerKey is null || !_providers.TryGetValue(providerKey, out var provider)) return (OptionsAccess.NoProvider, published, root, null);
        if (provider.AllowedRoles is not null && !provider.AllowedRoles.Any(r => request.Roles.Contains(r, StringComparer.OrdinalIgnoreCase))) return (OptionsAccess.ProviderForbidden, published, root, provider);
        return (OptionsAccess.Allowed, published, root, provider);
    }

    private static Dictionary<string, string?> ParametersOf(JsonObject root)
        => (root["parameters"] as JsonObject)?.ToDictionary(p => p.Key, p => (string?)DataSourceDefinitionKind.Str(p.Value) ?? p.Value?.ToJsonString(), StringComparer.Ordinal) ?? new Dictionary<string, string?>();

    /// <summary>
    /// SCRUM-1283: whether the user of <paramref name="request"/> may read the options of the data source <paramref name="key"/>, as <see cref="HydrateAsync"/> decides it: the hydrator's own
    /// decision (<see cref="DecideAsync"/>), then the provider's gate (<see cref="IAccessGate{TRequest}"/>, the check its load makes first: <see cref="OptionsAccess.Denied"/>).
    /// </summary>
    public async Task<OptionsAccess> AccessAsync(string key, PipelineRequest request, CancellationToken ct = default)
    {
        var (decided, _, root, provider) = await DecideAsync(key, request, ct);
        if (decided != OptionsAccess.Allowed || provider is not IAccessGate<DataSourceRequest> gate) return decided;
        return await gate.MayAsync(new DataSourceRequest(request.Culture, request.Roles, request.UserName, ParametersOf(root!), new Dictionary<string, string?>(StringComparer.Ordinal)), ct)
            ? OptionsAccess.Allowed : OptionsAccess.Denied;
    }

    /// <summary>SCRUM-767: the options of one data source for a part that is no form field (the filters of a page), decided and read as <see cref="HydrateAsync"/> does it.</summary>
    public async Task<(OptionsAccess Access, IReadOnlyList<FieldOption> Options)> OptionsAsync(string key, PipelineRequest request, CancellationToken ct = default)
    {
        var decided = await AccessAsync(key, request, ct);
        return decided == OptionsAccess.Allowed ? (decided, await LoadAsync(key, request, new(StringComparer.Ordinal), [], ct)) : (decided, []);
    }

    private async Task<IReadOnlyList<FieldOption>> LoadAsync(string key, PipelineRequest request, Dictionary<string, string?> query, List<string> problems, CancellationToken ct, JsonObject? inline = null)
    {
        var (decided, published, root, provider) = await DecideAsync(key, request, ct, inline);
        switch (decided)
        {
            case OptionsAccess.Missing: problems.Add($"The data source \"{key}\" does not exist."); return [];
            case OptionsAccess.Forbidden: problems.Add($"The user may not read the data source \"{key}\"."); return [];
            case OptionsAccess.NotOptions: problems.Add($"The data source \"{key}\" gives grid rows, not options."); return [];
            case OptionsAccess.NoProvider: problems.Add($"The provider of \"{key}\" is not registered."); return [];
            case OptionsAccess.ProviderForbidden: problems.Add($"The user may not read the provider \"{DataSourceDefinitionKind.Str(root!["provider"])}\"."); return [];
        }
        if (provider is null)
            return (root!["items"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(o => new FieldOption { Value = DataSourceDefinitionKind.Str(o["value"])!, Label = o["label"]!.Deserialize<TranslatableText>(PemsJson.Options)! }).ToList();

        var parameters = ParametersOf(root!);
        var dataRequest = new DataSourceRequest(request.Culture, request.Roles, request.UserName, parameters, query);
        if (cache is null || provider.CacheSeconds <= 0) return await provider.LoadAsync(dataRequest, ct);
        // SCRUM-574: shared by the users of one permission set; the key holds the definition hash, the sorted roles, the culture and the parameters
        var cacheKey = HydrationCache.Key(published!.ContentHash, request.Roles, request.Culture, "options:" + key + ":" + string.Join(';', parameters.Concat(query).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value)));
        return await cache.GetOrAddAsync(cacheKey, TimeSpan.FromSeconds(provider.CacheSeconds), () => provider.LoadAsync(dataRequest, ct));
    }
}

public enum DataStatus { Ok, NotFound, Forbidden, Invalid }

/// <summary>
/// SCRUM-1283: what <see cref="FormOptionsHydrator.AccessAsync"/> decided about a data source of options: <see cref="Forbidden"/> by its permission, <see cref="ProviderForbidden"/> by the provider's
/// roles, <see cref="Denied"/> by the provider's gate; <see cref="Missing"/>, <see cref="NotOptions"/> and <see cref="NoProvider"/> are a definition that is not set up.
/// </summary>
public enum OptionsAccess { Allowed, Missing, Forbidden, NotOptions, NoProvider, ProviderForbidden, Denied }

/// <summary>SCRUM-1302 (A13): <paramref name="HasMore"/> is true when rows follow the page (a tree picker asks the next page then).</summary>
public sealed record DataResult(DataStatus Status, IReadOnlyList<object>? Items = null, int Total = 0, string? Error = null, bool HasMore = false, string? Opened = null);

/// <summary>SCRUM-1090: a provider that asks the <c>permission</c> of its parameters itself (<see cref="RecordAccess.Permission"/>), so a source that reads it may hand its own on.</summary>
public interface IReadsUnderPermission;

/// <summary>Reads a grid data source definition: resolve, authorize (the definition's permission and the provider's roles), query with the standard grid request. Nothing is read for a user who may not.</summary>
public sealed class DataSourceExecutor(IDefinitionStore store, IDefinitionAccess access, IEnumerable<IGridDataProvider> providers)
{
    private readonly Dictionary<string, IGridDataProvider> _providers = providers.ToDictionary(p => p.Key, StringComparer.Ordinal);

    /// <summary>SCRUM-1283: the executor's own decision before a read: the definition's permission (with its grants) and the provider's roles. <see cref="QueryAsync"/> asks it.</summary>
    private async Task<bool> AllowedAsync(string key, JsonObject root, IGridDataProvider provider, IReadOnlyCollection<string> roles, CancellationToken ct)
        => await access.CanOpenAsync("data-source", key, DataSourceDefinitionKind.Str(root["permission"]), roles, ct)
            && DefinitionRoles.Allow(root, roles)
            && (provider.AllowedRoles is null || provider.AllowedRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)));

    /// <summary>
    /// The parameters of the definition. SCRUM-1090: <paramref name="under"/> is the permission of the source that reads this one (a rows-pipeline, never a request): a provider that asks the
    /// permission itself reads under it when its own parameters name none. The permission of the definition is asked before, as always.
    /// </summary>
    private static Dictionary<string, string?> ParametersOf(JsonObject root, IGridDataProvider provider, string? under)
    {
        var parameters = (root["parameters"] as JsonObject)?.ToDictionary(p => p.Key, p => (string?)DataSourceDefinitionKind.Str(p.Value) ?? p.Value?.ToJsonString(), StringComparer.Ordinal) ?? new Dictionary<string, string?>();
        if (!string.IsNullOrEmpty(under) && provider is IReadsUnderPermission) parameters.TryAdd(RecordAccess.Permission, under);
        return parameters;
    }

    /// <summary>
    /// SCRUM-1283: whether these roles may read the grid data source, as <see cref="QueryAsync"/> decides it before a row is read: not found (no grid, no provider), forbidden by the executor
    /// (<see cref="AllowedAsync"/>) or by the provider's gate (<see cref="IAccessGate{TRequest}"/>, the check its query makes first, which the executor answers as forbidden), else ok.
    /// </summary>
    public async Task<DataStatus> AccessAsync(string key, string culture, IReadOnlyCollection<string> roles, string? userName, string appKey = "core",
        CancellationToken ct = default, string? under = null)
    {
        var published = await store.GetPublishedAsync("data-source", key, appKey, ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root || DataSourceDefinitionKind.Str(root["kind"]) != "grid") return DataStatus.NotFound;
        if (DataSourceDefinitionKind.Str(root["provider"]) is not { } providerKey || !_providers.TryGetValue(providerKey, out var provider)) return DataStatus.NotFound;
        if (!await AllowedAsync(key, root, provider, roles, ct)) return DataStatus.Forbidden;
        if (provider is IAccessGate<GridDataRequest> gate)
        {
            var parameters = ParametersOf(root, provider, under);
            if (!await gate.MayAsync(new GridDataRequest(PEMS.Application.Grids.GridRequest.FromQuery([]), culture, roles, userName, parameters), ct)) return DataStatus.Forbidden;
        }
        return DataStatus.Ok;
    }

    public async Task<DataResult> QueryAsync(string key, IEnumerable<KeyValuePair<string, string?>> query, string culture, IReadOnlyCollection<string> roles, string? userName, string appKey = "core",
        CancellationToken ct = default, string? under = null)
    {
        var published = await store.GetPublishedAsync("data-source", key, appKey, ct);
        if (published is null) return new DataResult(DataStatus.NotFound);
        var root = (JsonObject)JsonNode.Parse(published.PayloadJson)!;
        if (DataSourceDefinitionKind.Str(root["kind"]) != "grid") return new DataResult(DataStatus.NotFound);   // a list of options is not served as rows
        var providerKey = DataSourceDefinitionKind.Str(root["provider"]);
        if (providerKey is null || !_providers.TryGetValue(providerKey, out var provider)) return new DataResult(DataStatus.NotFound);
        if (!await AllowedAsync(key, root, provider, roles, ct)) return new DataResult(DataStatus.Forbidden);

        var asked = query.ToList();
        PEMS.Application.Grids.GridRequest grid;
        try { grid = PEMS.Application.Grids.GridRequest.FromQuery(asked); }
        catch (PEMS.Application.Grids.GridQueryException ex) { return new DataResult(DataStatus.Invalid, Error: ex.Message); }
        var parameters = ParametersOf(root, provider, under);
        try
        {
            var values = asked.GroupBy(q => q.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);   // SCRUM-1302 (A13)
            var (items, total) = await provider.QueryAsync(new GridDataRequest(grid, culture, roles, userName, parameters, values), ct);
            return new DataResult(DataStatus.Ok, items, total, HasMore: (long)grid.Page * grid.PageSize < total, Opened: DataSourceDefinitionKind.Str(root[OpenedAction.Property]));
        }
        catch (PEMS.Application.Grids.GridQueryException ex) { return new DataResult(DataStatus.Invalid, Error: ex.Message); }
        catch (UnauthorizedAccessException) { return new DataResult(DataStatus.Forbidden); }
    }
}
