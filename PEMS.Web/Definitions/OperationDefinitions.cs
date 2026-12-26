using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-437 (the waves): service operations. A page whose actions go through a service with business rules (status sync, segregation of duties, numbering, notifications) must keep those rules, so it
// cannot be an entity write. Instead the existing service method is exposed to definitions, as it is, by an attribute on its interface method ([PemsOperation("WorkRequest.Submit", "WorkRequest.View")]):
// the catalog below finds every such method at start-up, and ONE generic handler (operation.invoke) runs it for an action definition. No adapter and no handler per operation: the service stays the only
// place of its rules, the definition says which operation a button runs and where its arguments come from, and the code checks the operation's permission, not the definition.

/// <summary>An operation found on a service interface: its model and action, the permission the code requires, and the method to call.</summary>
public sealed record OperationRegistration(string Model, string Action, string? Permission, Type ServiceType, MethodInfo Method)
{
    /// <summary>The roles that may run the operation (empty = any role that passes the permission check).</summary>
    public IReadOnlyList<string> Roles { get; init; } = [];

    public string Name => Model + "." + Action;
}

/// <summary>What a designer sees of an operation: the pair, the permission and the arguments the method takes (the actor and the cancellation token are supplied by the engine).</summary>
public sealed record OperationDescription(string Model, string Action, string? Permission, IReadOnlyList<string> Arguments, IReadOnlyList<string>? Roles = null);

public sealed class OperationCatalog
{
    private readonly Dictionary<(string Model, string Action), OperationRegistration> _operations = new();

    /// <summary>Scans the interfaces of the given assemblies for methods marked with <see cref="PemsOperationAttribute"/>.</summary>
    public static OperationCatalog Scan(params Assembly[] assemblies)
    {
        var catalog = new OperationCatalog();
        foreach (var type in assemblies.SelectMany(a => a.GetTypes()).Where(t => t.IsInterface))
            foreach (var method in type.GetMethods())
                if (method.GetCustomAttribute<PemsOperationAttribute>() is { } attr)
                {
                    if (catalog._operations.ContainsKey((attr.Model, attr.Action))) throw new InvalidOperationException($"The operation '{attr.Model}.{attr.Action}' is declared twice.");
                    catalog._operations[(attr.Model, attr.Action)] = new OperationRegistration(attr.Model, attr.Action, attr.Permission, type, method)
                    {
                        Roles = (attr.Roles ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    };
                }
        return catalog;
    }

    public OperationRegistration? Get(string? model, string? action) => model is not null && action is not null && _operations.TryGetValue((model, action), out var o) ? o : null;

    /// <summary>The models that have operations, and the actions of one model: what a designer chooses from.</summary>
    public IReadOnlyList<string> Models => _operations.Keys.Select(k => k.Model).Distinct(StringComparer.Ordinal).OrderBy(m => m, StringComparer.Ordinal).ToList();
    public IReadOnlyList<string> Actions(string model) => _operations.Keys.Where(k => k.Model == model).Select(k => k.Action).OrderBy(a => a, StringComparer.Ordinal).ToList();

    public IReadOnlyList<OperationDescription> Describe()
        => _operations.Values.OrderBy(o => o.Model, StringComparer.Ordinal).ThenBy(o => o.Action, StringComparer.Ordinal)
            .Select(o => new OperationDescription(o.Model, o.Action, o.Permission, o.Method.GetParameters().Where(p => IsPlain(p.ParameterType)).Select(p => p.Name!).ToList(), o.Roles)).ToList();

    private static bool IsPlain(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t == typeof(string) || t.IsPrimitive || t == typeof(decimal) || t == typeof(DateTime) || t.IsEnum;
    }
}

/// <summary>
/// <c>operation.invoke</c>: runs a registered service operation. Parameters: <c>model</c> and <c>action</c> (the pair the service method is marked with) and <c>args</c> (parameter name to source: <c>field:name</c> a value of the form or button, <c>literal:text</c>, or
/// <c>context:employeeId|roles|userName|culture|ip|userAgent|userId|disciplineId</c>; a parameter without an entry reads the field of the same name). A parameter that is a record (an "actor") is built from the context by the names of its
/// constructor parameters. The method's answer <c>(bool Success, string? Error)</c>, <c>bool</c> or none is turned into the outcome of the action; a refusal shows the service's own message.
/// </summary>
public sealed class OperationInvokeAction(IServiceScopeFactory scopes, OperationCatalog catalog) : IActionHandler, IAccessGate<ActionInvocation>
{
    /// <summary>SCRUM-1283: the gate of the run (<see cref="OperationReader.MayRunAsync"/> for the operation of the parameters); true when they name none.</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (catalog.Get(Str(invocation.Parameters?["model"]), Str(invocation.Parameters?["action"])) is not { } op) return true;
        using var scope = ActionScope.Open(scopes);
        return await OperationReader.MayRunAsync(scope.ServiceProvider, op, invocation.Roles, ct);
    }

    public string Key => "operation.invoke";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    /// <summary>SCRUM-635: the upload profiles an operation file argument may name (the checks of the upload guard: allow-list, size, content, malware hook).</summary>
    internal static readonly IReadOnlyDictionary<string, UploadProfile> UploadProfiles = new Dictionary<string, UploadProfile>(StringComparer.Ordinal)
    {
        ["attachment"] = UploadProfile.Attachment, ["image"] = UploadProfile.Image, ["spreadsheet"] = UploadProfile.Spreadsheet, ["csv"] = UploadProfile.Csv,
        ["pdf"] = UploadProfile.Pdf, ["licenceFile"] = UploadProfile.LicenceFile, ["migrationPackage"] = UploadProfile.MigrationPackage
    };

    private static readonly HashSet<string> ContextNames = new(StringComparer.OrdinalIgnoreCase) { "employeeId", "roles", "userName", "culture", "ip", "userAgent", "userId", "disciplineId" };

    /// <summary>A record whose constructor takes only simple values (a positional "input" record): built from the sources the definition lists for each constructor parameter (default: the form field of the same name).</summary>
    private static bool IsInput(Type t)
    {
        if (!t.IsClass || t == typeof(string) || t == typeof(OperationFile) || IsFileList(t) || IsTextList(t) || IsIdList(t) || t.GetConstructors().Length == 0) return false;
        var taken = Widest(t).GetParameters();
        return taken.Length > 0 && taken.All(p => OperationReader.IsSimple(p.ParameterType)) && !taken.All(p => ContextNames.Contains(p.Name!));
    }

    /// <summary>A plain options object (settable simple properties, no constructor arguments), such as a completion-data record: its properties are bound from the form values of the same name (first letter lower-case), or from the sources the definition lists for them.</summary>
    private static bool IsBag(Type t) => t.IsClass && t != typeof(string) && t.GetConstructor(Type.EmptyTypes) is not null && Settable(t).Any();

    private static IEnumerable<PropertyInfo> Settable(Type t) => t.GetProperties().Where(p => p.CanWrite && OperationReader.IsSimple(p.PropertyType));

    private static ConstructorInfo Widest(Type type) => type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();

    private static string CamelCase(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>The text of a simple source: <c>literal:text</c>, <c>context:name</c>, <c>field:name</c>, or SCRUM-1268 <c>fields:prefix</c>: every posted field whose name starts so, as one JSON object of texts.</summary>
    public static string? SourceText(string source, IReadOnlyDictionary<string, string?> values, IReadOnlyDictionary<string, object?> context)
    {
        if (source.StartsWith("literal:")) return source[8..];
        if (source.StartsWith("context:")) return EntityJson.Show(context[source[8..]]);
        if (!source.StartsWith("fields:")) return values.GetValueOrDefault(source[6..]);
        var posted = values.Where(v => v.Key.StartsWith(source[7..], StringComparison.Ordinal)).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
        return System.Text.Json.JsonSerializer.Serialize(posted);
    }

    private static bool IsSource(string? s) => s is not null
        && (s.StartsWith("field:") && s.Length > 6 || s.StartsWith("fields:") && s.Length > 7 || s.StartsWith("file:") && s.Length > 5
            || s.StartsWith("literal:") || s.StartsWith("context:") && ContextNames.Contains(s[8..]));

    /// <summary>SCRUM-818: a list of numbers (List&lt;int&gt;, IReadOnlyList&lt;int&gt;, int[]) is bound from the repeated form field of the source field:name (the values arrive as one comma separated text; a checkbox group).</summary>
    private static bool IsIdList(Type t) => t == typeof(int[]) || IsListOf(t, typeof(int), typeof(List<int>));

    private static bool IsFileList(Type t) => IsListOf(t, typeof(OperationFile), typeof(List<OperationFile>));

    /// <summary>A generic type of <paramref name="item"/> that takes the list the engine builds (<paramref name="list"/>).</summary>
    private static bool IsListOf(Type t, Type item, Type list) => t.IsGenericType && t.GetGenericArguments() is [var one] && one == item && t.IsAssignableFrom(list);

    /// <summary>SCRUM-635: a parameter that gets uploaded files: the bytes of one, one with its name, or a list of them.</summary>
    private static bool IsFile(Type t) => t == typeof(byte[]) || t == typeof(OperationFile) || IsFileList(t);

    private const int MaxTextListItems = 500;
    private const int MaxTextListLength = 200;

    private static bool IsTextList(Type t) => t != typeof(string) && typeof(IEnumerable<string>).IsAssignableFrom(t);

    /// <summary>A list of text named "...Roles" is the roles of the user (context:roles); any other optional list of text is not settable from a definition and is passed as null.</summary>
    private static bool IsRoles(ParameterInfo p) => p.Name!.EndsWith("Roles", StringComparison.OrdinalIgnoreCase);

    private const string SourceRule = "A source is field:name, literal:text or context:employeeId|roles|userName|culture.";

    private static void WrongSource(List<DefinitionFieldError> errors, string at, string message = SourceRule) => errors.Add(new(at, "wrong-source", "Def_Err_Type", message));

    private static void UnknownParameter(List<DefinitionFieldError> errors, string at, string message) => errors.Add(new(at, "unknown-parameter", "Def_Err_UnknownField", message));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var model = Str(parameters?["model"]);
        if (catalog.Get(model, Str(parameters?["action"])) is not { } op)
        {
            if (model is null || !catalog.Models.Contains(model))
                return [new("/model", "unknown-model", "Def_Err_UnknownOperation", $"parameters.model must be one of: {string.Join(", ", catalog.Models)}.")];
            return [new("/action", "unknown-action", "Def_Err_UnknownOperation", $"parameters.action of {model} must be one of: {string.Join(", ", catalog.Actions(model))}.")];
        }
        var errors = new List<DefinitionFieldError>();
        if (parameters!["guard"] is JsonObject guard) CheckGuard(guard, errors);
        else if (parameters["guard"] is not null) errors.Add(new("/guard", "wrong-guard", "Def_Err_Type", "guard is an object: { resource, action, resourceId, mode }."));
        // SCRUM-781: require = { field: message } must be true before the operation runs; precondition = another operation ({ model, action, args }) that must succeed first
        if (parameters["require"] is not null and not JsonObject) errors.Add(new("/require", "wrong-require", "Def_Err_Type", "require is an object: { fieldName: { en, fa } }."));
        if (parameters["precondition"] is JsonObject pre) errors.AddRange(ValidateParameters(pre).Select(e => e with { Pointer = "/precondition" + e.Pointer }));
        else if (parameters["precondition"] is not null) errors.Add(new("/precondition", "wrong-precondition", "Def_Err_Type", "precondition is an operation: { model, action, args }."));
        errors.AddRange(PhaseGuard.Validate(parameters[PhaseGuard.Setting], IsSource));
        var args = parameters["args"] as JsonObject ?? [];
        foreach (var (name, source) in args) CheckArgument(op, name, source, errors);
        foreach (var p in op.Method.GetParameters()) CheckParameter(op, p, args, parameters["upload"] as JsonObject, errors);
        return errors;
    }

    private static void CheckGuard(JsonObject guard, List<DefinitionFieldError> errors)
    {
        foreach (var key in guard.Select(kv => kv.Key).Where(k => k is not ("resource" or "action" or "resourceId" or "mode" or "message")))
            UnknownParameter(errors, "/guard/" + key, $"'{key}' is not a guard setting (resource, action, resourceId, mode, message).");
        if (string.IsNullOrWhiteSpace(Str(guard["resource"])) || string.IsNullOrWhiteSpace(Str(guard["action"])))
            errors.Add(new("/guard", "wrong-guard", "Def_Err_Required", "A guard names the resource and the action of the access decision (for example Production and Approve)."));
        if (guard["resourceId"] is { } id && !IsSource(Str(id))) WrongSource(errors, "/guard/resourceId");
        if (Str(guard["mode"]) is not (null or "sod" or "strict"))
            errors.Add(new("/guard/mode", "wrong-guard", "Def_Err_Type", "mode is sod (only a separation-of-duties refusal stops the action) or strict (anything but an explicit allow stops it)."));
    }

    /// <summary>One entry of <c>args</c>: a source for a value, or an object of sources for a record or an options object.</summary>
    private static void CheckArgument(OperationRegistration op, string name, JsonNode? source, List<DefinitionFieldError> errors)
    {
        var at = "/args/" + name;
        if (op.Method.GetParameters().FirstOrDefault(p => p.Name == name)?.ParameterType is not { } type) UnknownParameter(errors, at, $"'{name}' is not a parameter of {op.Name}.");
        else if (source is not JsonObject parts) { if (!IsSource(Str(source))) WrongSource(errors, at); }
        else if (IsInput(type)) CheckParts(parts, Widest(type).GetParameters().Select(p => p.Name!).ToHashSet(StringComparer.OrdinalIgnoreCase), "value");
        else if (IsBag(type)) CheckParts(parts, Settable(type).Select(p => p.Name).ToHashSet(StringComparer.Ordinal), "property");
        else WrongSource(errors, at, $"'{name}' of {op.Name} is not an options object.");

        void CheckParts(JsonObject given, HashSet<string> known, string word)
        {
            foreach (var (part, partSource) in given)
                if (!known.Contains(part)) UnknownParameter(errors, $"{at}/{part}", $"'{part}' is not a {word} of {name}.");
                else if (!IsSource(Str(partSource))) WrongSource(errors, $"{at}/{part}");
        }
    }

    /// <summary>One parameter of the operation: a value that is not simple needs the source its type asks for.</summary>
    private static void CheckParameter(OperationRegistration op, ParameterInfo p, JsonObject args, JsonObject? upload, List<DefinitionFieldError> errors)
    {
        var (type, at, source) = (p.ParameterType, "/args/" + p.Name, Str(args[p.Name!]) ?? "");
        if (type == typeof(CancellationToken) || OperationReader.IsSimple(type) || IsIdList(type)) return;   // an id list: field:name, a comma separated list of numbers
        if (IsFile(type))
        {
            // SCRUM-635: the bytes of an uploaded file: args names the form field as file:field and the action names the upload profile
            if (!source.StartsWith("file:")) WrongSource(errors, at, $"The file parameter '{p.Name}' of {op.Name} takes file:field.");
            if (!UploadProfiles.ContainsKey(Str(upload?["profile"]) ?? ""))
                errors.Required("/upload", $"upload: {{ profile, maxFileMb }} is required for a file parameter; profile is one of: {string.Join(", ", UploadProfiles.Keys)}.");
        }
        else if (IsTextList(type) && IsRoles(p))
        {
            if (source != "context:roles") WrongSource(errors, at, $"The list parameter '{p.Name}' of {op.Name} is the roles of the user: set it to context:roles.");
        }
        else if (IsTextList(type))
        {
            // SCRUM-824: a list of text values is the repeated values of one form field (field:name, joined by commas on the wire), each value kept as text
            if (args.ContainsKey(p.Name!) && !source.StartsWith("field:")) WrongSource(errors, at, $"The list '{p.Name}' of {op.Name} takes field:name (the repeated values of one form field).");
        }
        else if (!IsBag(type) && !IsInput(type) && (type.GetConstructors().Length == 0 || Widest(type).GetParameters().Any(cp => !ContextNames.Contains(cp.Name!))))
            errors.Add(new("/operation", "unsupported-parameter", "Def_Err_Type", $"The parameter '{p.Name}' of {op.Name} is neither a simple value nor an object built from the context (employeeId, roles, userName, culture)."));
    }

    /// <summary>
    /// The access-control decision of the old controllers, as a setting of the action: <c>guard: { resource, action, resourceId, mode }</c>. It asks IAccessControlService (scope + separation of duties,
    /// one audit row) before the service is called. mode "sod" (default, the behaviour of the Production Order controller) stops only a separation-of-duties refusal; mode "strict"
    /// stops everything except an explicit allow, and a user without identity. Null = the action may go on.
    /// </summary>
    internal static async Task<ActionOutcome?> EvaluateGuardAsync(IServiceProvider services, JsonObject guard, ActionInvocation invocation, Dictionary<string, object?> context, int? userId)
    {
        var access = services.GetRequiredService<PEMS.Application.Interfaces.IAccessControlService>();
        var resource = Str(guard["resource"])!;
        var action = Str(guard["action"])!;
        var strict = Str(guard["mode"]) == "strict";
        var source = Str(guard["resourceId"]);
        var resourceId = source is null ? null : SourceText(source, invocation.Values, context);

        if (userId is null)
        {
            if (!strict) return null;                    // the old controller let an unidentified caller through to the permission check
            try { await access.RecordDenialAsync(null, resource, action, resourceId, invocation.IpAddress, AccessDecisionReason.DeniedByPolicy, "The signed-in user could not be identified."); }
            catch (Exception) { /* an audit failure never becomes an allow */ }
            return ActionOutcome.NotPermitted;
        }

        AccessDecision? decision;
        try
        {
            decision = await access.AuthorizeAsync(new AccessControlRequest
            {
                UserId = userId.Value, ResourceName = resource, ActionName = action, ResourceId = resourceId, IpAddress = invocation.IpAddress
            });
        }
        catch (Exception) when (strict) { return ActionOutcome.NotPermitted; }

        if (decision?.Reason == AccessDecisionReason.DeniedBySoD)
            return ActionOutcome.Refused(string.IsNullOrWhiteSpace(decision.Detail)
                ? Msg("Under the separation-of-duties policy you may not do this.", "طبق سیاست تفکیک وظایف، این اقدام برای شما مجاز نیست.")
                : TranslatableText.Literal(decision.Detail));
        return strict && decision is not { Allowed: true, Reason: AccessDecisionReason.Allow } ? ActionOutcome.NotPermitted : null;
    }

    /// <summary>A named value of an operation's answer; null when the answer has no such property.</summary>
    private static object? Read(object answer, string name) => answer.GetType().GetProperty(name)?.GetValue(answer);

    /// <summary>SCRUM-816: a result object with SecretValue (and SecretLabel, SecretTitle, SecretNote, BackUrl, BackLabel as resource keys) is a value to show once; a result with Success false is a refusal.</summary>
    private static ActionSecret? SecretOf(IServiceProvider services, object answer)
    {
        if (Read(answer, "SecretValue") is not string { Length: > 0 } value || Read(answer, "Success") is false) return null;
        string? Key(string name) => Read(answer, name) as string;
        TranslatableText Text(string? key, string fallback) => ResultMessage(services, (true, string.IsNullOrWhiteSpace(key) ? fallback : key, []));
        var note = Key("SecretNote");
        return new ActionSecret(Text(Key("SecretTitle"), "Secret"), string.IsNullOrWhiteSpace(note) ? null : Text(note, note),
            [new SecretItem(Text(Key("SecretLabel"), "Secret"), value)], Key("BackUrl"), Text(Key("BackLabel"), "Back"));
    }

    /// <summary>A result object with Bytes (and FileName, ContentType) is a file for the user to download; a result with Success false is a refusal, not a file (SCRUM-635).</summary>
    private static FileResult? FileOf(object answer)
    {
        if (Read(answer, "Bytes") is not byte[] bytes || Read(answer, "Success") is false) return null;
        return new FileResult(bytes, Read(answer, "FileName") as string ?? "download", Read(answer, "ContentType") as string ?? "application/octet-stream");
    }

    /// <summary>SCRUM-817: a result object with a NewId (the id of the row a command created) gives {result} to the redirect, as a plain int answer does.</summary>
    private static IReadOnlyDictionary<string, string?>? ReturnedOf(object answer)
        => Read(answer, "NewId") is { } id ? new Dictionary<string, string?> { ["result"] = Convert.ToString(id, CultureInfo.InvariantCulture) } : null;

    /// <summary>A result object of the shape { Success, Error, Args } (the Po result of procurement and its kind): the refusal text is the Error, a resource key when the shared resources know it (filled with Args), in both languages.</summary>
    private static (bool Success, string? Error, object?[] Args)? ResultOf(object answer)
    {
        if (Read(answer, "Success") is not bool ok)
        {
            var message = Read(answer, "Message") as string;
            if (Read(answer, "Succeeded") is bool done) return (done, message, []);
            return message is not null && answer.GetType().IsClass && answer is not string ? (true, message, []) : null;
        }
        var args = Read(answer, "Args") as object?[] ?? [];
        var error = Read(answer, "Error") as string ?? Read(answer, "ErrorKey") as string;
        var detail = Read(answer, "Detail") as string;
        if (!ok && !string.IsNullOrWhiteSpace(detail) && args.Length == 0) args = [detail];      // the detail is the first argument of the message ({0}) when there is no other
        return (ok, error, args);
    }

    /// <summary>SCRUM-767: the text of an <see cref="OperationAnswer"/> in both languages; null when it has none.</summary>
    private static TranslatableText? AnswerText(OperationAnswer answer)
        => answer.Message is not { } en ? null : answer.MessageFa is { } fa ? Msg(en, fa) : TranslatableText.Literal(en);

    /// <summary>SCRUM-1272: a result object with <c>MessageFa</c> (the migrator center's answers) carries the Persian text of its message itself.</summary>
    private static TranslatableText WithFa(TranslatableText text, object answer) =>
        Read(answer, "MessageFa") is string { Length: > 0 } fa ? text.With("fa", fa) : text;

    private static TranslatableText ResultMessage(IServiceProvider services, (bool Success, string? Error, object?[] Args) result)
    {
        var key = result.Error ?? "The operation was refused.";
        var localizer = services.GetService<Microsoft.Extensions.Localization.IStringLocalizer<PEMS.Web.Resources.SharedResource>>();
        string In(string culture)
        {
            var previous = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                return localizer?[key, result.Args!] is { ResourceNotFound: false } text ? text.Value : key;
            }
            finally { CultureInfo.CurrentUICulture = previous; }
        }
        return Msg(In("en"), In("fa"));
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var op = catalog.Get(Str(invocation.Parameters?["model"]), Str(invocation.Parameters?["action"]));
        if (op is null) return ActionOutcome.NotSetUp;
        using var scope = ActionScope.Open(scopes);
        if (!await OperationReader.MayRunAsync(scope.ServiceProvider, op, invocation.Roles, ct))      // SCRUM-773: an operation may also name the roles that can run it; SCRUM-1283: the gate MayAsync asks
            return ActionOutcome.NotPermitted;

        // SCRUM-781: fields that must be ticked (a confirmation), then a precondition operation of a service (entitlement, state) that must succeed
        if (Unconfirmed(invocation) is { } unconfirmed) return unconfirmed;
        if (invocation.Parameters?["precondition"] is JsonObject precondition)
        {
            var check = await ExecuteAsync(invocation with { Parameters = precondition }, ct);
            if (!check.Ok) return check;
        }

        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var identity = invocation.UserName is null ? null : await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct);
        var employeeId = identity?.EmployeeId;
        var disciplineId = employeeId is null ? null : await db.Employees.Where(e => e.EmployeeId == employeeId).Select(e => (int?)e.DisciplineId).FirstOrDefaultAsync(ct);
        var context = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["employeeId"] = employeeId, ["roles"] = invocation.Roles.ToList(), ["userName"] = invocation.UserName, ["culture"] = invocation.Culture,
            ["userId"] = identity?.Id, ["disciplineId"] = disciplineId, ["ip"] = invocation.IpAddress, ["userAgent"] = invocation.UserAgent
        };

        if (invocation.Parameters?["guard"] is JsonObject guard)
        {
            var refusal = await EvaluateGuardAsync(scope.ServiceProvider, guard, invocation, context, identity?.Id);
            if (refusal is not null) return refusal;
        }

        string? Resolve(string? source) => source is null ? null : SourceText(source, invocation.Values, context);
        var caller = new PhaseCaller(identity?.Id, invocation.UserName, employeeId, invocation.Roles.ToList(), invocation.IpAddress);
        PhaseGuardPlan? phasePlan = null;
        if (invocation.Parameters?[PhaseGuard.Setting] is JsonObject phaseGuard)
        {
            var (refusal, plan) = await PhaseGuard.AuthorizeAsync(scope.ServiceProvider, phaseGuard, Resolve, caller);
            if (refusal is not null) return refusal;
            phasePlan = plan;
        }

        var values = new List<object?>();
        foreach (var p in op.Method.GetParameters())
        {
            var (value, refused) = await ArgumentAsync(scope.ServiceProvider, p, invocation, context, ct);
            if (refused is not null) return refused;
            values.Add(value);
        }

        var service = scope.ServiceProvider.GetRequiredService(op.ServiceType);
        object? answer;
        try
        {
            var task = op.Method.Invoke(service, values.ToArray())!;
            await (Task)task;
            answer = task.GetType().IsGenericType ? task.GetType().GetProperty("Result")!.GetValue(task) : null;
        }
        catch (TargetInvocationException ex) when (IsBusinessRule(ex.InnerException))
        {
            return ActionOutcome.Refused(TranslatableText.Literal(ex.InnerException!.Message));
        }

        var outcome = OutcomeOf(scope.ServiceProvider, answer);
        if (outcome.Ok && phasePlan is not null)
        {
            var arguments = op.Method.GetParameters().Zip(values, (p, v) => (p.Name!, v)).ToDictionary(x => x.Item1, x => x.v, StringComparer.OrdinalIgnoreCase);
            await PhaseGuard.RecordAsync(scope.ServiceProvider, phasePlan, caller, arguments, answer);
        }
        return outcome;
    }

    /// <summary>A refusal the service threw is shown, a business rule thrown as a plain Exception (MOC) too; a crash is not.</summary>
    private static bool IsBusinessRule(Exception? ex)
        => ex is InvalidOperationException or UnauthorizedAccessException or DbUpdateConcurrencyException || ex?.GetType() == typeof(Exception);

    /// <summary>The refusal of the first field of <c>require</c> that is not ticked; null when all are.</summary>
    private static ActionOutcome? Unconfirmed(ActionInvocation invocation)
    {
        foreach (var (field, message) in invocation.Parameters?["require"] as JsonObject ?? [])
        {
            if (invocation.Values.GetValueOrDefault(field) is "true" or "on" or "1" or "True") continue;
            return ActionOutcome.Refused(message is JsonObject texts
                ? Msg(Str(texts["en"]) ?? "Confirm first.", Str(texts["fa"]) ?? "ابتدا تأیید کنید.")
                : TranslatableText.Literal(Str(message) ?? "Confirm first."));
        }
        return null;
    }

    private static ActionOutcome NotValid(string? name) => ActionOutcome.Refused(Msg($"The value of '{name}' is not valid.", $"مقدار «{name}» معتبر نیست."));

    private static ActionOutcome Missing(string? name) => ActionOutcome.Refused(Msg($"'{name}' is required.", $"«{name}» الزامی است."));

    /// <summary>The value of one parameter of the operation, by its type: a file, a list, a plain value, an object built from fields, or a value of the caller; or the refusal of what was sent.</summary>
    private static async Task<(object? Value, ActionOutcome? Refused)> ArgumentAsync(IServiceProvider services, ParameterInfo p, ActionInvocation invocation, Dictionary<string, object?> context, CancellationToken ct)
    {
        var type = p.ParameterType;
        var args = invocation.Parameters?["args"] as JsonObject;
        var arg = args?[p.Name!];
        if (type == typeof(CancellationToken)) return (ct, null);
        if (IsFile(type)) return await FilesAsync(services, p, Str(arg), invocation, ct);
        if (IsIdList(type)) return Ids(p, Str(arg), invocation);
        if (IsTextList(type)) return IsRoles(p) ? (invocation.Roles.ToList(), null) : Texts(p, Str(arg), invocation);
        if (OperationReader.IsSimple(type)) return Plain(type, p.Name!, Str(arg) ?? "field:" + p.Name, p.HasDefaultValue, invocation, context);
        if (IsInput(type)) return Input(type, arg as JsonObject ?? [], invocation, context);
        if (IsBag(type))
        {
            // only built when the definition names it: an optional options object stays null otherwise
            var named = args?.ContainsKey(p.Name!) == true;
            return named ? Bag(type, arg as JsonObject ?? [], invocation, context) : (p.HasDefaultValue ? p.DefaultValue : null, null);
        }
        var ctor = Widest(type);
        var given = ctor.GetParameters().Select(cp => context[cp.Name!] is List<string> roles && cp.ParameterType != typeof(List<string>) ? roles.AsReadOnly() : context[cp.Name!]);
        return (ctor.Invoke(given.ToArray()), null);
    }

    /// <summary>A file is a byte[] (required, the file of the field), an <see cref="OperationFile"/> (optional: null when none is chosen) or a list of them (every file of the field, none is an empty
    /// list); source "file:&lt;field&gt;", else the parameter name (SCRUM-685).</summary>
    private static async Task<(object? Value, ActionOutcome? Refused)> FilesAsync(IServiceProvider services, ParameterInfo p, string? source, ActionInvocation invocation, CancellationToken ct)
    {
        var (type, fileField) = (p.ParameterType, source?.StartsWith("file:") == true ? source[5..] : p.Name!);
        var chosen = (invocation.Files ?? []).Where(f => f.Field == fileField && f.Length > 0).ToList();
        if (type == typeof(byte[]) && chosen.Count == 0) return (null, ActionOutcome.Refused(fileField, Msg("Choose a file.", "یک فایل انتخاب کنید.")));
        if (chosen.Count == 0) return (type == typeof(OperationFile) ? null : new List<OperationFile>(), null);
        var upload = invocation.Parameters?["upload"] as JsonObject;
        var uploadGuard = services.GetService<IUploadGuard>();
        if (uploadGuard is null || upload is null || !UploadProfiles.TryGetValue(Str(upload["profile"]) ?? "", out var profile))
            return (null, ActionOutcome.NotSetUp);
        var limitMb = WholeNumber(upload["maxFileMb"]) ?? 0;
        var read = new List<OperationFile>();
        foreach (var file in type == typeof(OperationFile) || type == typeof(byte[]) ? chosen.Take(1) : chosen)
        {
            if (limitMb > 0 && file.Length > limitMb * 1024L * 1024L)
                return (null, ActionOutcome.Refused(fileField, Msg($"File {file.FileName} is larger than {limitMb} MB.", $"حجم فایل {file.FileName} بیش از {limitMb} مگابایت است.")));
            var check = await uploadGuard.CheckAsync(profile, file.FileName, file.ContentType, file.Length, file.Open, ct);
            if (!check.Ok) return (null, ActionOutcome.Refused(fileField, Msg($"File {file.FileName} was refused ({check.Error}).", $"فایل {file.FileName} رد شد ({check.Error}).")));
            await using var stream = file.Open();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            read.Add(new OperationFile(file.FileName, file.ContentType, buffer.ToArray()));
        }
        return (type == typeof(byte[]) ? read[0].Bytes : type == typeof(OperationFile) ? read[0] : read, null);
    }

    private static (object? Value, ActionOutcome? Refused) Ids(ParameterInfo p, string? source, ActionInvocation invocation)
    {
        source ??= "field:" + p.Name;
        var text = source.StartsWith("literal:") ? source[8..] : invocation.Values.GetValueOrDefault(source.StartsWith("field:") ? source[6..] : p.Name!);
        var ids = new List<int>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (int.TryParse(FormEngine.NormalizeDigits(part), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) ids.Add(id);
            else return (null, NotValid(p.Name));
        return (p.ParameterType == typeof(int[]) ? ids.ToArray() : ids, null);
    }

    /// <summary>SCRUM-824: the repeated values of the field named by field:name (the same field as the parameter when no source is given); at most <see cref="MaxTextListItems"/> values of
    /// <see cref="MaxTextListLength"/> characters, empty ones dropped.</summary>
    private static (object? Value, ActionOutcome? Refused) Texts(ParameterInfo p, string? source, ActionInvocation invocation)
    {
        var field = source?.StartsWith("field:") == true ? source[6..] : p.Name!;
        var items = (invocation.Values.GetValueOrDefault(field) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (items.Count > MaxTextListItems || items.Any(x => x.Length > MaxTextListLength)) return (null, NotValid(p.Name));
        return (p.ParameterType.IsArray ? items.ToArray() : items, null);
    }

    /// <summary>A plain value: refused when it does not fit the type, and when a number or a date is missing that has no default (a missing checkbox is false).</summary>
    private static (object? Value, ActionOutcome? Refused) Plain(Type type, string name, string source, bool optional, ActionInvocation invocation, Dictionary<string, object?> context)
    {
        var text = SourceText(source, invocation.Values, context);
        var converted = EntityJson.Convert(type, text);
        if (converted is EntityJson.NotConvertible) return (null, NotValid(name));
        var needed = type.IsValueType && Nullable.GetUnderlyingType(type) is null && type != typeof(bool);
        return needed && !optional && string.IsNullOrWhiteSpace(text) ? (null, Missing(name)) : (converted, null);
    }

    private static (object? Value, ActionOutcome? Refused) Input(Type type, JsonObject map, ActionInvocation invocation, Dictionary<string, object?> context)
    {
        var ctor = Widest(type);
        var built = new List<object?>();
        foreach (var cp in ctor.GetParameters())
        {
            var source = Str(map.FirstOrDefault(kv => string.Equals(kv.Key, cp.Name, StringComparison.OrdinalIgnoreCase)).Value) ?? "field:" + CamelCase(cp.Name!);
            var (value, refused) = Plain(cp.ParameterType, cp.Name!, source, false, invocation, context);
            if (refused is not null) return (null, refused);
            built.Add(value);
        }
        return (ctor.Invoke(built.ToArray()), null);
    }

    private static (object? Value, ActionOutcome? Refused) Bag(Type type, JsonObject map, ActionInvocation invocation, Dictionary<string, object?> context)
    {
        var bag = Activator.CreateInstance(type)!;
        foreach (var property in Settable(type))
        {
            var (value, refused) = Plain(property.PropertyType, property.Name, Str(map[property.Name]) ?? "field:" + CamelCase(property.Name), true, invocation, context);
            if (refused is not null) return (null, refused);
            property.SetValue(bag, value);
        }
        return (bag, null);
    }

    /// <summary>What the operation answered: (bool Success, string? Error), an <see cref="OperationAnswer"/> or a bool; anything else is a success.</summary>
    private static ActionOutcome OutcomeOf(IServiceProvider services, object? answer) => answer switch
    {
        OperationAnswer told => told.Success ? ActionOutcome.Done(AnswerText(told)) : ActionOutcome.Refused(AnswerText(told) ?? Msg("The operation was refused.", "عملیات پذیرفته نشد.")),
        bool ok => ok ? ActionOutcome.Done() : ActionOutcome.Refused(Msg("The operation was refused.", "عملیات پذیرفته نشد.")),
        ITuple t when t.Length >= 2 && t[0] is bool success => success ? ActionOutcome.Done() : ActionOutcome.Refused(TranslatableText.Literal(t[1] as string ?? "The operation was refused.")),
        int created => ActionOutcome.Done(returned: new Dictionary<string, string?> { ["result"] = created.ToString(CultureInfo.InvariantCulture) }),   // SCRUM-760: the id a command created is {result} in the redirect
        _ when answer is not null && SecretOf(services, answer) is { } secret => ActionOutcome.Revealed(secret),
        _ when answer is not null && FileOf(answer) is { } produced => ActionOutcome.Download(produced),
        _ when answer is not null && ResultOf(answer) is { } result => Told(services, answer, result),
        _ => ActionOutcome.Done()
    };

    private static ActionOutcome Told(IServiceProvider services, object answer, (bool Success, string? Error, object?[] Args) result)
    {
        if (!result.Success) return ActionOutcome.Refused(WithFa(ResultMessage(services, result), answer));
        return ActionOutcome.Done(result.Error is null ? null : WithFa(ResultMessage(services, result), answer), returned: ReturnedOf(answer));
    }
}
