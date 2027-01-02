using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.UI.Abstractions;
using PEMS.Web.Licensing;

namespace PEMS.Web.Definitions;

/// <summary>Runs a stored action: resolve the definition, authorize (the definition's permission and the handler's roles), confirm with a security key when the
/// definition declares <c>stepUp</c>, run the handler, return what to tell the user and where to go. A redirect may use <c>{name}</c>: a value the handler
/// returned, else a value of the request.</summary>
public sealed class ActionExecutor(IDefinitionStore store, IDefinitionAccess access, IEnumerable<IActionHandler> handlers, IStepUpVerifier? stepUp = null,
    ActionConventions? conventions = null, ParameterSettings? settings = null, LicenseStateHolder? licence = null)
{
    private readonly Dictionary<string, IActionHandler> _handlers = handlers.ToDictionary(h => h.Key, StringComparer.Ordinal);
    private readonly ActionConventions _conventions = conventions ?? new ActionConventions(store);

    /// <summary>The action of a key as it runs: the stored one, or the conventional one of a model with the stored override merged over it; null when there is
    /// none.</summary>
    public async Task<JsonObject?> ResolveAsync(string key, string appKey = "core", CancellationToken ct = default)
    {
        var published = await store.GetPublishedAsync("action", key, appKey, ct);
        return await _conventions.ResolveAsync(key, published is null ? null : JsonNode.Parse(published.PayloadJson) as JsonObject, appKey, ct);
    }

    /// <summary>The <c>parameters</c> of a published action (null when there is none): an edit form uses them to know which row to load and how its fields map
    /// to the row.</summary>
    public async Task<JsonObject?> ParametersAsync(string key, string appKey = "core", CancellationToken ct = default)
        => (await ResolveAsync(key, appKey, ct))?["parameters"] as JsonObject;

    /// <summary>The action asks for a security key before it runs.</summary>
    public async Task<bool> AsksKeyAsync(string key, string appKey = "core", CancellationToken ct = default)
        => (await ResolveAsync(key, appKey, ct))?["stepUp"] is JsonObject;

    private Task<bool> AllowedAsync(string key, JsonObject root, IActionHandler handler, IReadOnlyCollection<string> roles, CancellationToken ct)
        => DefinitionRoles.MayAsync(access, "action", key, root, handler.AllowedRoles, roles, ct);

    private async Task<ActionOutcome> ForbiddenAsync(string key, JsonObject root, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (Str(root["permission"]) is not { } permission || permission.LastIndexOf('.') is not (> 0 and var dot)
            || await access.CanOpenAsync("action", key, permission, roles, ct)) return ActionOutcome.NotPermitted;
        var (module, right) = (permission[..dot], permission[(dot + 1)..]);
        return ActionOutcome.Refused(EngineText("definition.yourRoleDoesNotHave", right, module));
    }

    /// <summary>Whether <paramref name="invocation"/> may run the action, as <see cref="RunAsync"/> decides it before anything is written.</summary>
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
        if (licence?.Current.WritesAllowed == false && !handler.OnlyReads && !LicenceFreeSurfaces.IsFree("/a/" + key))
            return new ActionResult(ActionStatus.Refused, ActionOutcome.Refused(EngineText("licence.readOnly")), null, null);
        if (root["stepUp"] is JsonObject confirmation && await UnconfirmedAsync(confirmation, invocation, ct) is { } unconfirmed) return unconfirmed;

        var parameters = settings is null ? root["parameters"] : await settings.FilledAsync(root["parameters"], ct, invocation.Culture);
        // a write that lost to a unique index is a refusal, not an error page
        var outcome = await WriteConflicts.GuardAsync(() => handler.ExecuteAsync(invocation with { Parameters = parameters as JsonObject }, ct));
        var address = Str(root["redirect"]);
        // An error brings the user back to the address the action goes to, when every {name} of it is a value that was posted (the page the form came from),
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

    private async Task<ActionResult?> UnconfirmedAsync(JsonObject confirmation, ActionInvocation invocation, CancellationToken ct)
    {
        var refused = ActionOutcome.Refused(EngineText("definition.confirmYourSecurityKeyContinue"));
        // a definition that needs a confirmation never runs without a verifier
        if (stepUp is null) return new ActionResult(ActionStatus.Refused, refused, null, null);
        var asked = new StepUpRequest(invocation.UserName, Str(confirmation["resource"]) ?? "", Str(confirmation["action"]) ?? "",
            invocation.Values.GetValueOrDefault("webAuthnAssertionJson"), invocation.IpAddress);
        var check = await stepUp.VerifyAsync(asked, ct);
        return check.Status switch
        {
            StepUpStatus.Challenge => new ActionResult(ActionStatus.StepUpRequired, refused, null, null, check.OptionsJson),
            StepUpStatus.Denied => new ActionResult(ActionStatus.Refused,
                ActionOutcome.Refused(EngineText("definition.securityKeyConfirmationRefused")), null, null),
            _ => null
        };
    }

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
/// request.</summary>
public sealed class DataSourceExecutor(IDefinitionStore store, IDefinitionAccess access, IEnumerable<IGridDataProvider> providers,
    ParameterSettings? settings = null)
{
    private readonly Dictionary<string, IGridDataProvider> _providers = providers.ToDictionary(p => p.Key, StringComparer.Ordinal);

    // a read written in a stage has no key, so no grants and no permission of its own: the gate of the provider decides, under the permission of its pipeline
    private async Task<bool> AllowedAsync(GridSource source, JsonObject root, IGridDataProvider provider, IReadOnlyCollection<string> roles,
        CancellationToken ct)
        => source.Read is not null ? DefinitionRoles.HasOne(provider.AllowedRoles, roles)
            : await DefinitionRoles.MayAsync(access, "data-source", source.Key, root, provider.AllowedRoles, roles, ct);

    private async Task<(JsonObject Root, IGridDataProvider Provider)?> GridAsync(GridSource source, string appKey, CancellationToken ct)
    {
        if (source.Read is { } read)
            return _providers.TryGetValue(RecordGridProvider.ProviderKey, out var rows) ? (new JsonObject { ["parameters"] = read.DeepClone() }, rows) : null;
        var published = await store.GetPublishedAsync("data-source", source.Key, appKey, ct);
        if (published is null || JsonNode.Parse(published.PayloadJson) is not JsonObject root || Str(root["kind"]) != "grid") return null;
        return Str(root["provider"]) is { } provider && _providers.TryGetValue(provider, out var registered) ? (root, registered) : null;
    }

    // the rows of a module that is switched off, by the key of the source or by the model it reads: there are none, whoever asks
    private bool IsOff(GridSource source, JsonObject? root)
        => root is null ? source.Read is null && store.IsOff("/d/" + source.Key) : store.IsOffModel(Str((root["parameters"] as JsonObject)?["model"]));

    /// <summary>Whether all the rows of a data source belong to a module that is switched off, so what shows them is not drawn.</summary>
    public Task<bool> IsOffAsync(string key, CancellationToken ct) => store.IsOffSourceAsync(key, null, ct);

    /// <summary>The parameters of the definition. <paramref name="under"/> is the permission of the source that reads this one (a rows-pipeline, never a
    /// request): a provider that asks the permission itself reads under it when its own parameters name none.</summary>
    internal static Dictionary<string, string?> ParametersOf(JsonNode? given, IGridDataProvider? provider = null, string? under = null)
    {
        var parameters = (given as JsonObject ?? []).ToDictionary(p => p.Key, p => AsText(p.Value), StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(under) && provider is IReadsUnderPermission) parameters.TryAdd(RecordAccess.Permission, under);
        return parameters;
    }

    /// <summary>Whether these roles may read the grid data source, as <see cref="QueryAsync"/> decides it before a row is read.</summary>
    public async Task<DataStatus> AccessAsync(GridSource source, string culture, IReadOnlyCollection<string> roles, string? userName, string appKey = "core",
        CancellationToken ct = default, string? under = null)
    {
        if (await GridAsync(source, appKey, ct) is not { } found) return IsOff(source, null) ? DataStatus.Ok : DataStatus.NotFound;
        var (root, provider) = found;
        if (IsOff(source, root)) return DataStatus.Ok;
        if (!await AllowedAsync(source, root, provider, roles, ct)) return DataStatus.Forbidden;
        if (provider is IAccessGate<GridDataRequest> gate)
        {
            // the sources of shared stages count too
            var parameters = ParametersOf(settings is null ? root["parameters"] : await settings.WithStagesAsync(root["parameters"], ct), provider, under);
            if (!await gate.MayAsync(new GridDataRequest(GridRequest.FromQuery([]), culture, roles, userName, parameters), ct)) return DataStatus.Forbidden;
        }
        return DataStatus.Ok;
    }

    public async Task<DataResult> QueryAsync(GridSource source, IEnumerable<KeyValuePair<string, string?>> query, string culture,
        IReadOnlyCollection<string> roles, string? userName, string appKey = "core", CancellationToken ct = default, string? under = null)
    {
        if (await GridAsync(source, appKey, ct) is not { } found)
            return IsOff(source, null) ? new DataResult(DataStatus.Ok, []) : new DataResult(DataStatus.NotFound);
        var (root, provider) = found;
        if (IsOff(source, root)) return new DataResult(DataStatus.Ok, []);
        if (!await AllowedAsync(source, root, provider, roles, ct)) return new DataResult(DataStatus.Forbidden);

        var asked = query.ToList();
        GridRequest grid;
        try { grid = GridRequest.FromQuery(asked); }
        catch (GridQueryException ex) { return new DataResult(DataStatus.Invalid, Error: ex.Message); }
        var parameters = ParametersOf(settings is null ? root["parameters"] : await settings.FilledAsync(root["parameters"], ct, culture),
            provider, under);
        try
        {
            var values = asked.GroupBy(q => q.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.OrdinalIgnoreCase);
            var request = new GridDataRequest(grid, culture, roles, userName, parameters, values);
            var (items, total) = await provider.QueryAsync(request, ct);
            return new DataResult(DataStatus.Ok, items, total, HasMore: (long)grid.Page * grid.PageSize < total, Opened: Str(root[OpenedAction.Property]),
                Told: request.Told.Count == 0 ? null : string.Join(' ', request.Told.Distinct()));
        }
        catch (GridQueryException ex) { return new DataResult(DataStatus.Invalid, Error: ex.Message, Told: ex.ForUser ? ex.Message : null); }
        catch (UnauthorizedAccessException) { return new DataResult(DataStatus.Forbidden); }
    }
}
