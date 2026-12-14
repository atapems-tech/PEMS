using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1320: the generic read and write of the named queries and actions of the function home (PEMS.Web/Functions/<Module>/), so a read or a write operation moves out of an
// XOperations service without a provider, a handler or a controller of its own:
//   choices: { "kind": "provider", "provider": "computed-options", "parameters": { "query": "tasks.type-options", "args": { "id": "param:id" }, "value": "value", "label": "label" } }
//   write:   { "kind": "handler", "handler": "named-action", "parameters": { "action": "tasks.rank", "args": { "id": "field:id", "up": "literal:true" }, "upload": { "profile", "maxFileMb" } } }
// The query's or the action's own permission and roles are checked first (a definition cannot widen them). An argument is field:name (the posted value), literal:text,
// context:userName|culture, or file:field (an uploaded file, checked by the upload guard with the definition's profile as a write operation's file was); without args the
// posted values go as they are. A business refusal (InvalidOperationException, UnauthorizedAccessException, a concurrency conflict, a plain Exception) is shown with its message,
// as a write operation's was.

/// <summary>SCRUM-1320: choices from a named query (parameters: query, args, value and label: the row names; default "value").</summary>
public sealed class ComputedOptionsProvider(IServiceScopeFactory scopes, IEnumerable<INamedQuery> queries) : IDataSourceProvider, IAccessGate<DataSourceRequest>
{
    private readonly IReadOnlyDictionary<string, INamedQuery> _queries = ComputedSources.Index(queries);

    public const string ProviderKey = "computed-options";
    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (EntityJson.Str(parameters?["query"]) is not { } queryName)
            errors.Add(new("/query", "required", "Def_Err_Required", "query is the name of a registered named query (module.query)."));
        else if (!_queries.ContainsKey(queryName))
            errors.Add(new("/query", "unknown-query", "Def_Err_Unknown", $"'{queryName}' is not a registered named query."));
        if (parameters?["args"] is { } args && args is not JsonObject) errors.Add(new("/args", "wrong-type", "Def_Err_Type", "args is an object: name to value."));
        foreach (var column in new[] { "value", "label" })
            if (parameters?[column] is { } n && EntityJson.Str(n) is not { Length: > 0 }) errors.Add(new("/" + column, "wrong-type", "Def_Err_Type", $"{column} is the name of a column of the rows."));
        return errors;
    }

    /// <summary>The gate of the run: the query's permission and roles (<see cref="ComputedSources.MayRunAsync"/>); true for an unknown query, which the run answers with no choices.</summary>
    public async Task<bool> MayAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (request.Parameters.GetValueOrDefault("query") is not { } name || !_queries.TryGetValue(name, out var query)) return true;
        using var scope = ActionScope.Open(scopes);
        return await ComputedSources.MayRunAsync(scope.ServiceProvider, query, request.Roles, ct);
    }

    /// <summary>The choices: no choices for a caller the query refuses, as a read operation's choices.</summary>
    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (request.Parameters.GetValueOrDefault("query") is not { } name || !_queries.TryGetValue(name, out var query)) return [];
        using var scope = ActionScope.Open(scopes);
        if (!await ComputedSources.MayRunAsync(scope.ServiceProvider, query, request.Roles, ct)) return [];
        var call = new NamedQueryCall(ComputedSources.Args(request.Parameters.GetValueOrDefault("args"), [], request.Query), [], null, request.Roles, request.UserName, request.Culture,
            scope.ServiceProvider);
        IReadOnlyList<IReadOnlyDictionary<string, object?>> rows;
        try { (rows, _) = await query.RunAsync(call, ct); }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException) { return []; }   // a business refusal of a read gives no choices, as before
        var value = request.Parameters.GetValueOrDefault("value") ?? "value";
        var label = request.Parameters.GetValueOrDefault("label") ?? value;
        static string Show(IReadOnlyDictionary<string, object?> r, string column) => r.TryGetValue(column, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";
        return rows.Select(r => new FieldOption { Value = Show(r, value), Label = TranslatableText.Literal(Show(r, label)) }).ToList();
    }
}

/// <summary>SCRUM-1320: the <c>named-action</c> handler: runs a named action (<see cref="INamedAction"/>) of the function home by its name, after its own permission and roles.</summary>
public sealed class NamedActionHandler(IServiceScopeFactory scopes, IEnumerable<INamedAction> actions) : IActionHandler, IAccessGate<ActionInvocation>
{
    private readonly IReadOnlyDictionary<string, INamedAction> _actions = Index(actions);

    /// <summary>The actions by name. Two actions with one name, or a name that is not slugs joined by a dot (module first), stop the start.</summary>
    public static IReadOnlyDictionary<string, INamedAction> Index(IEnumerable<INamedAction> actions)
    {
        var index = new Dictionary<string, INamedAction>(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var action in actions)
        {
            if (!ComputedSources.IsName(action.Name)) problems.Add($"The named action '{action.Name}' ({action.GetType().Name}) is not named module.action (lowercase slugs).");
            else if (!index.TryAdd(action.Name, action)) problems.Add($"Two named actions are named '{action.Name}': {index[action.Name].GetType().Name} and {action.GetType().Name}.");
        }
        if (problems.Count > 0) throw new InvalidOperationException(string.Join(" ", problems));
        return index;
    }

    public const string HandlerKey = "named-action";
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static readonly TranslatableText NotSetUp = TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است."));
    private static readonly TranslatableText MayNot = TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید."));

    private INamedAction? Find(string? name) => name is not null && _actions.TryGetValue(name, out var found) ? found : null;

    /// <summary>Who may run <paramref name="action"/>: its permission (null = any signed-in user) and one of its roles when it names any. The gate and the run ask this one method.</summary>
    public static async Task<bool> MayRunAsync(IServiceProvider services, INamedAction action, IReadOnlyCollection<string> roles, CancellationToken ct)
        => await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(action.Permission, roles, ct)
           && (action.Roles is not { Count: > 0 } only || roles.Any(r => only.Contains(r, StringComparer.OrdinalIgnoreCase)));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (Find(EntityJson.Str(parameters?["action"])) is null)
            errors.Add(new("/action", "unknown-action", "Def_Err_Unknown", "action is the name of a registered named action (module.action)."));
        if (parameters?["args"] is { } argsNode)
        {
            if (argsNode is not JsonObject args) errors.Add(new("/args", "wrong-type", "Def_Err_Type", "args is an object: name to source."));
            else
                foreach (var (argName, source) in args)
                    if (!IsSource(EntityJson.Str(source))) errors.Add(new("/args/" + argName, "wrong-source", "Def_Err_Type", "A source is field:name, literal:text, context:userName|culture|employeeId|userId or file:field."));
        }
        if (parameters?["upload"] is { } up && (up is not JsonObject u || !OperationInvokeAction.UploadProfiles.ContainsKey(EntityJson.Str(u["profile"]) ?? "")))
            errors.Add(new("/upload", "wrong-type", "Def_Err_Type", $"upload is {{ profile, maxFileMb }}; profile is one of: {string.Join(", ", OperationInvokeAction.UploadProfiles.Keys)}."));
        return errors;
    }

    private static bool IsSource(string? s) => s is not null && (s.StartsWith("field:", StringComparison.Ordinal) && s.Length > 6 || s.StartsWith("literal:", StringComparison.Ordinal)
        || s is "context:userName" or "context:culture" or "context:employeeId" or "context:userId" || s.StartsWith("file:", StringComparison.Ordinal) && s.Length > 5);

    /// <summary>The gate of the run (<see cref="MayRunAsync"/>); true when the parameters name no registered action (refused for the definition, not the user).</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (Find(EntityJson.Str(invocation.Parameters?["action"])) is not { } action) return true;
        using var scope = ActionScope.Open(scopes);
        return await MayRunAsync(scope.ServiceProvider, action, invocation.Roles, ct);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (Find(EntityJson.Str(invocation.Parameters?["action"])) is not { } action) return ActionOutcome.Refused(NotSetUp);
        using var scope = ActionScope.Open(scopes);
        if (!await MayRunAsync(scope.ServiceProvider, action, invocation.Roles, ct)) return ActionOutcome.Refused(MayNot);

        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        var files = new Dictionary<string, NamedActionFile>(StringComparer.Ordinal);
        (int UserId, int? EmployeeId)? identity = null;   // the signed-in user's id and employee, read once when an argument asks for them (as a write operation's context)
        async Task<(int UserId, int? EmployeeId)?> IdentityAsync()
        {
            if (identity is null && invocation.UserName is not null
                && await scope.ServiceProvider.GetRequiredService<PEMS.Persistence.Context.PEMSDbContext>().Users.Where(u => u.UserName == invocation.UserName)
                    .Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct) is { } user)
                identity = (user.Id, user.EmployeeId);
            return identity;
        }
        if (invocation.Parameters?["args"] is not JsonObject args)
            foreach (var (name, value) in invocation.Values) values[name] = value;
        else
            foreach (var (name, sourceNode) in args)
            {
                var source = EntityJson.Str(sourceNode) ?? "";
                if (source.StartsWith("file:", StringComparison.Ordinal))
                {
                    var field = source[5..];
                    if ((invocation.Files ?? []).FirstOrDefault(f => f.Field == field && f.Length > 0) is not { } chosen) continue;
                    var upload = invocation.Parameters?["upload"] as JsonObject;
                    var guard = scope.ServiceProvider.GetService<IUploadGuard>();
                    if (guard is null || upload is null || !OperationInvokeAction.UploadProfiles.TryGetValue(EntityJson.Str(upload["profile"]) ?? "", out var profile)) return ActionOutcome.Refused(NotSetUp);
                    var limitMb = upload["maxFileMb"] is JsonValue lv && lv.TryGetValue<int>(out var mb) ? mb : 0;
                    if (limitMb > 0 && chosen.Length > limitMb * 1024L * 1024L)
                        return ActionOutcome.Refused(field, TranslatableText.Of(("en", $"File {chosen.FileName} is larger than {limitMb} MB."), ("fa", $"حجم فایل {chosen.FileName} بیش از {limitMb} مگابایت است.")));
                    var check = await guard.CheckAsync(profile, chosen.FileName, chosen.ContentType, chosen.Length, chosen.Open, ct);
                    if (!check.Ok) return ActionOutcome.Refused(field, TranslatableText.Of(("en", $"File {chosen.FileName} was refused ({check.Error})."), ("fa", $"فایل {chosen.FileName} رد شد ({check.Error}).")));
                    await using var stream = chosen.Open();
                    using var buffer = new MemoryStream();
                    await stream.CopyToAsync(buffer, ct);
                    files[name] = new NamedActionFile(field, chosen.FileName, buffer.ToArray());
                    continue;
                }
                values[name] = source.StartsWith("literal:", StringComparison.Ordinal) ? source[8..]
                    : source == "context:employeeId" ? (await IdentityAsync())?.EmployeeId?.ToString(CultureInfo.InvariantCulture)
                    : source == "context:userId" ? (await IdentityAsync())?.UserId.ToString(CultureInfo.InvariantCulture)
                    : source == "context:userName" ? invocation.UserName
                    : source == "context:culture" ? invocation.Culture
                    : source.StartsWith("field:", StringComparison.Ordinal) ? invocation.Values.GetValueOrDefault(source[6..])
                    : null;
            }

        NamedFunctionResult result;
        try
        {
            result = await action.RunAsync(new NamedActionCall(values, invocation.Roles, invocation.UserName, invocation.Culture, scope.ServiceProvider, files), ct);
        }
        catch (NamedValueException ex)
        {
            return ActionOutcome.Refused(TranslatableText.Of(("en", ex.En), ("fa", ex.Fa)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or DbUpdateConcurrencyException || ex.GetType() == typeof(Exception))   // a business rule thrown as before
        {
            return ActionOutcome.Refused(TranslatableText.Literal(ex.Message));
        }
        if (!result.Ok) return ActionOutcome.Refused(TranslatableText.Of(("en", result.ReasonEn ?? result.ReasonFa ?? ""), ("fa", result.ReasonFa ?? result.ReasonEn ?? "")));
        return ActionOutcome.Done(returned: result.Returned);
    }
}

/// <summary>
/// SCRUM-1320: the values of a named query's <c>args</c> or of a named action's posted values, converted as a read or write operation converted its arguments (<c>EntityJson.Convert</c>:
/// Persian digits, invariant numbers and dates; an empty value is null, or the default of a value type that is not nullable). A value that does not fit refuses the action in both languages.
/// </summary>
public static class NamedValues
{
    public static T? Get<T>(IReadOnlyDictionary<string, string?> values, string name)
    {
        var converted = EntityJson.Convert(typeof(T), values.GetValueOrDefault(name));
        if (converted is EntityJson.NotConvertible) throw new NamedValueException($"The value of '{name}' is not valid.", $"مقدار «{name}» معتبر نیست.");
        return converted is null ? default : (T)converted;
    }

    /// <summary>A list of whole numbers posted as one comma separated text (a checkbox group), as a write operation's list of ids.</summary>
    public static List<int> Ids(IReadOnlyDictionary<string, string?> values, string name)
    {
        var ids = new List<int>();
        foreach (var part in (values.GetValueOrDefault(name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (int.TryParse(FormEngine.NormalizeDigits(part), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) ids.Add(id);
            else throw new NamedValueException($"The value of '{name}' is not valid.", $"مقدار «{name}» معتبر نیست.");
        return ids;
    }
}

/// <summary>SCRUM-1320: a posted value that does not fit its type; the action is refused with this text in both languages.</summary>
public sealed class NamedValueException(string en, string fa) : InvalidOperationException(en)
{
    public string En { get; } = en;
    public string Fa { get; } = fa;
}
