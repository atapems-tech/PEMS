using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// Runs a stored action: resolve the definition, authorize (the definition's permission and the handler's roles), confirm with a security key when the
/// definition declares <c>stepUp</c>, run the handler, return what to tell the user and where to go. A redirect may use <c>{name}</c>: a value the handler
/// returned, else a value of the request.
/// </summary>
public sealed class ActionExecutor(IDefinitionStore store, IDefinitionAccess access, IEnumerable<IActionHandler> handlers, IStepUpVerifier? stepUp = null,
    ActionConventions? conventions = null, ParameterSettings? settings = null)
{
    private readonly Dictionary<string, IActionHandler> _handlers = handlers.ToDictionary(h => h.Key, StringComparer.Ordinal);
    private readonly ActionConventions _conventions = conventions ?? new ActionConventions(store);

    /// <summary>The action of a key as it runs: the stored one, or the conventional one of a record type with the stored override merged over it; null when
    /// there is none.</summary>
    public async Task<JsonObject?> ResolveAsync(string key, string appKey = "core", CancellationToken ct = default)
    {
        var published = await store.GetPublishedAsync("action", key, appKey, ct);
        return await _conventions.ResolveAsync(key, published is null ? null : JsonNode.Parse(published.PayloadJson) as JsonObject, appKey, ct);
    }

    /// <summary>The <c>parameters</c> of a published action (null when there is none): an edit form uses them to know which row to load and how its fields map
    /// to the row.</summary>
    public async Task<JsonObject?> ParametersAsync(string key, string appKey = "core", CancellationToken ct = default)
        => (await ResolveAsync(key, appKey, ct))?["parameters"] as JsonObject;

    /// <summary>The executor's own decision before a run: the definition's permission (with its grants) and the handler's roles. <see cref="RunAsync"/> asks
    /// it.</summary>
    private Task<bool> AllowedAsync(string key, JsonObject root, IActionHandler handler, IReadOnlyCollection<string> roles, CancellationToken ct)
        => DefinitionRoles.MayAsync(access, "action", key, root, handler.AllowedRoles, roles, ct);

    /// <summary>The refusal of a forbidden action: the right the user lacks, when it is the definition's permission.</summary>
    private async Task<ActionOutcome> ForbiddenAsync(string key, JsonObject root, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (Str(root["permission"]) is not { } permission || permission.LastIndexOf('.') is not (> 0 and var dot)
            || await access.CanOpenAsync("action", key, permission, roles, ct)) return ActionOutcome.NotPermitted;
        var (module, right) = (permission[..dot], permission[(dot + 1)..]);
        return ActionOutcome.Refused(Msg(
            $"Your role does not have the right «{right}» of the module «{module}».", $"نقش کاربر اجازه‌ی «{right}» روی ماژول «{module}» را ندارد."));
    }

    /// <summary>
    /// whether <paramref name="invocation"/> may run the action, as <see cref="RunAsync"/> decides it before anything is written: not found, forbidden by the
    /// executor (<see cref="AllowedAsync"/>), refused by the handler's own gate (<see cref="IAccessGate{TRequest}"/>, the check its run makes first), else
    /// allowed (<see cref="ActionAccess.Allowed"/>; a step-up or a refusal of the values may still follow).
    /// </summary>
    public async Task<ActionAccess> AccessAsync(string key, ActionInvocation invocation, string appKey = "core", CancellationToken ct = default)
    {
        var root = await ResolveAsync(key, appKey, ct);
        if (root is null || Str(root["handler"]) is not { } handlerKey || !_handlers.TryGetValue(handlerKey, out var handler)) return ActionAccess.NotFound;
        if (!await AllowedAsync(key, root, handler, invocation.Roles, ct)) return ActionAccess.Forbidden;
        if (handler is IAccessGate<ActionInvocation> gate && !await gate.MayAsync(invocation with { Parameters = root["parameters"] as JsonObject }, ct))
            return ActionAccess.Denied;
        return ActionAccess.Allowed;
    }

    public async Task<ActionResult> RunAsync(string key, ActionInvocation invocation, string appKey = "core", CancellationToken ct = default)
    {
        var root = await ResolveAsync(key, appKey, ct);
        if (root is null || Str(root["handler"]) is not { } handlerKey || !_handlers.TryGetValue(handlerKey, out var handler))
            return new ActionResult(ActionStatus.NotFound, null, null, null);
        if (!await AllowedAsync(key, root, handler, invocation.Roles, ct))
            return new ActionResult(ActionStatus.Forbidden, await ForbiddenAsync(key, root, invocation.Roles, ct), null, null);
        if (root["stepUp"] is JsonObject confirmation && await UnconfirmedAsync(confirmation, invocation, ct) is { } unconfirmed) return unconfirmed;

        var parameters = settings is null ? root["parameters"] : await settings.FilledAsync(root["parameters"], ct);
        // a write that lost to a unique index is a refusal, not an error page
        var outcome = await WriteConflicts.GuardAsync(() => handler.ExecuteAsync(invocation with { Parameters = parameters as JsonObject }, ct));
        var address = Str(root["redirect"]);
        // an error brings the user back to the address the action goes to, when every {name} of it is a value that was posted (the page the form came from),
        // not to the home page
        if (!outcome.Ok)
            return new ActionResult(ActionStatus.Refused, outcome, null, Filled(address, name => invocation.Values.GetValueOrDefault(name), whole: true));

        var success = root["success"]?.Deserialize<TranslatableText>(PemsJson.Options);
        // {name} in a redirect is a value the action returned (the id it created, {step.id} of action.steps) or a value of the request (the id of the record it
        // ran on), so "to the new record" is data, not code
        var redirect = Filled(outcome.Redirect ?? address, name => outcome.Returned is not null && outcome.Returned.TryGetValue(name, out var returned)
            ? returned : invocation.Values.GetValueOrDefault(name));
        return new ActionResult(ActionStatus.Ok, outcome, outcome.Message ?? success, redirect, null, On(root["redirectBack"]));
    }

    /// <summary>The answer to a caller who has not confirmed with a security key; null when they have.</summary>
    private async Task<ActionResult?> UnconfirmedAsync(JsonObject confirmation, ActionInvocation invocation, CancellationToken ct)
    {
        var refused = ActionOutcome.Refused(Msg("Confirm with your security key to continue.", "برای ادامه با کلید امنیتی خود تأیید کنید."));
        // a definition that needs a confirmation never runs without a verifier
        if (stepUp is null) return new ActionResult(ActionStatus.Refused, refused, null, null);
        var asked = new StepUpRequest(invocation.UserName, Str(confirmation["resource"]) ?? "", Str(confirmation["action"]) ?? "",
            invocation.Values.GetValueOrDefault("webAuthnAssertionJson"), invocation.Values.GetValueOrDefault("webAuthnOptionsJson"), invocation.IpAddress);
        var check = await stepUp.VerifyAsync(asked, ct);
        return check.Status switch
        {
            StepUpStatus.Challenge => new ActionResult(ActionStatus.StepUpRequired, refused, null, null, check.OptionsJson),
            StepUpStatus.Denied => new ActionResult(ActionStatus.Refused,
                ActionOutcome.Refused(Msg("The security key confirmation was refused.", "تأیید با کلید امنیتی پذیرفته نشد.")), null, null),
            _ => null
        };
    }

    /// <summary>An address with every <c>{name}</c> of it filled in, escaped; <paramref name="whole"/>: null when a value is missing or empty.</summary>
    private static string? Filled(string? address, Func<string, string?> valueOf, bool whole = false)
    {
        if (address is null) return null;
        var missing = false;
        var filled = Regex.Replace(address, @"\{([\w.]+)\}", m =>
        {
            var value = valueOf(m.Groups[1].Value);
            missing |= string.IsNullOrEmpty(value);
            return Uri.EscapeDataString(value ?? "");
        });
        return whole && missing ? null : filled;
    }
}

/// <summary>Reads a grid data source definition: resolve, authorize (the definition's permission and the provider's roles), query with the standard grid
/// request. Nothing is read for a user who may not.</summary>
public sealed class DataSourceExecutor(IDefinitionStore store, IDefinitionAccess access, IEnumerable<IGridDataProvider> providers,
    ParameterSettings? settings = null)
{
    private readonly Dictionary<string, IGridDataProvider> _providers = providers.ToDictionary(p => p.Key, StringComparer.Ordinal);

    /// <summary>The executor's own decision before a read: the definition's permission (with its grants) and the provider's roles. <see cref="QueryAsync"/>
    /// asks it.</summary>
    private Task<bool> AllowedAsync(string key, JsonObject root, IGridDataProvider provider, IReadOnlyCollection<string> roles, CancellationToken ct)
        => DefinitionRoles.MayAsync(access, "data-source", key, root, provider.AllowedRoles, roles, ct);

    /// <summary>The published grid data source of a key with its provider; null when there is none (a list of options is not served as rows).</summary>
    private async Task<(JsonObject Root, IGridDataProvider Provider)?> GridAsync(string key, string appKey, CancellationToken ct)
    {
        var published = await store.GetPublishedAsync("data-source", key, appKey, ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root || Str(root["kind"]) != "grid") return null;
        return Str(root["provider"]) is { } provider && _providers.TryGetValue(provider, out var registered) ? (root, registered) : null;
    }

    /// <summary>
    /// The parameters of the definition. <paramref name="under"/> is the permission of the source that reads this one (a rows-pipeline, never a request): a
    /// provider that asks the permission itself reads under it when its own parameters name none. The permission of the definition is asked before, as always.
    /// </summary>
    internal static Dictionary<string, string?> ParametersOf(JsonNode? given, IGridDataProvider? provider = null, string? under = null)
    {
        var parameters = (given as JsonObject ?? []).ToDictionary(p => p.Key, p => AsText(p.Value), StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(under) && provider is IReadsUnderPermission) parameters.TryAdd(RecordAccess.Permission, under);
        return parameters;
    }

    /// <summary>
    /// whether these roles may read the grid data source, as <see cref="QueryAsync"/> decides it before a row is read: not found (no grid, no provider),
    /// forbidden by the executor (<see cref="AllowedAsync"/>) or by the provider's gate (<see cref="IAccessGate{TRequest}"/>, the check its query makes first,
    /// which the executor answers as forbidden), else ok.
    /// </summary>
    public async Task<DataStatus> AccessAsync(string key, string culture, IReadOnlyCollection<string> roles, string? userName, string appKey = "core",
        CancellationToken ct = default, string? under = null)
    {
        if (await GridAsync(key, appKey, ct) is not { } found) return DataStatus.NotFound;
        var (root, provider) = found;
        if (!await AllowedAsync(key, root, provider, roles, ct)) return DataStatus.Forbidden;
        if (provider is IAccessGate<GridDataRequest> gate)
        {
            // the sources of shared stages count too
            var parameters = ParametersOf(settings is null ? root["parameters"] : await settings.WithStagesAsync(root["parameters"], ct), provider, under);
            if (!await gate.MayAsync(new GridDataRequest(GridRequest.FromQuery([]), culture, roles, userName, parameters), ct)) return DataStatus.Forbidden;
        }
        return DataStatus.Ok;
    }

    public async Task<DataResult> QueryAsync(string key, IEnumerable<KeyValuePair<string, string?>> query, string culture, IReadOnlyCollection<string> roles,
        string? userName, string appKey = "core",
        CancellationToken ct = default, string? under = null)
    {
        if (await GridAsync(key, appKey, ct) is not { } found) return new DataResult(DataStatus.NotFound);
        var (root, provider) = found;
        if (!await AllowedAsync(key, root, provider, roles, ct)) return new DataResult(DataStatus.Forbidden);

        var asked = query.ToList();
        GridRequest grid;
        try { grid = GridRequest.FromQuery(asked); }
        catch (GridQueryException ex) { return new DataResult(DataStatus.Invalid, Error: ex.Message); }
        var parameters = ParametersOf(settings is null ? root["parameters"] : await settings.FilledAsync(root["parameters"], ct), provider, under);
        try
        {
            var values = asked.GroupBy(q => q.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
            var (items, total) = await provider.QueryAsync(new GridDataRequest(grid, culture, roles, userName, parameters, values), ct);
            return new DataResult(DataStatus.Ok, items, total, HasMore: (long)grid.Page * grid.PageSize < total, Opened: Str(root[OpenedAction.Property]));
        }
        catch (GridQueryException ex) { return new DataResult(DataStatus.Invalid, Error: ex.Message); }
        catch (UnauthorizedAccessException) { return new DataResult(DataStatus.Forbidden); }
    }
}
