using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1321: an action calls a named function by its name (design §3.5a rule 2: "workflow effects and actions call a function by slug, and map its inputs from fields"):
//   { "kind": "handler", "handler": "function.call", "parameters": { "function": "shop.close-order", "args": { "orderId": "field:id", "ip": "context:ip" },
//     "guard": { "resource": "Shop", "action": "Approve", "resourceId": "field:id", "mode": "strict" } } }
// The function gets every posted value by its field name, with the args laid over them (field:name, literal:text, or context:employeeId|roles|userName|culture|ip|userAgent|userId|disciplineId,
// the context operation.invoke gave). Only a function that declares its permission in code (ICodePermission; null = any signed-in user) may be called by an action: the code decides who may
// run it, never the definition. The guard is the access-control decision of operation.invoke (scope and separation of duties, one audit row), asked the same way. The answer: done (its
// reasons, when given, are the message; its Returned values feed the redirect's {name}), or refused with its reason in both languages. A missing or invalid argument is refused with the words
// operation.invoke used.
// SCRUM-1320 (W1-D, joined in train 7: function.call is the one action handler of the home; named-action is gone): an argument file:field is the file uploaded in that field, checked by
// the upload guard with the action's "upload": { "profile", "maxFileMb" } before the function runs, as a write operation's file was; the function gets it as a NamedFunctionFile. A function
// may also be the validate of an entity write ({ function, args }).

/// <summary><c>function.call</c>: runs a named function (<see cref="INamedFunction"/>) for an action (see the comment above).</summary>
public sealed class FunctionCallAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "function.call";

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    private static readonly HashSet<string> ContextNames = new(StringComparer.OrdinalIgnoreCase) { "employeeId", "roles", "userName", "culture", "ip", "userAgent", "userId", "disciplineId" };

    private static bool IsSource(string s) => s.StartsWith("field:", StringComparison.Ordinal) && s.Length > 6 || s.StartsWith("literal:", StringComparison.Ordinal)
        || s.StartsWith("context:", StringComparison.Ordinal) && ContextNames.Contains(s[8..]) || s.StartsWith("file:", StringComparison.Ordinal) && s.Length > 5;

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    private static readonly TranslatableText NotSetUp = Msg("The action is not set up.", "کنش درست تنظیم نشده است.");
    private static readonly TranslatableText MayNot = Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید.");

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        if (EntityJson.Str(parameters?["function"]) is not { } name || !ComputedSources.IsName(name))
            errors.Add(new("/function", "required", "Def_Err_Required", "function is the name of a named function (module.name)."));
        if (parameters?["args"] is { } args)
        {
            if (args is not JsonObject map) errors.Add(new("/args", "wrong-type", "Def_Err_Type", "args is an object: argument name to source."));
            else
                foreach (var (arg, source) in map)
                    if (!IsSource(EntityJson.Str(source) ?? ""))
                        errors.Add(new("/args/" + arg, "wrong-source", "Def_Err_Type", "A source is field:name, literal:text, context:employeeId|roles|userName|culture|ip|userAgent|userId|disciplineId or file:field."));
        }
        if (parameters?["upload"] is { } up && (up is not JsonObject u || !OperationInvokeAction.UploadProfiles.ContainsKey(EntityJson.Str(u["profile"]) ?? "")))   // SCRUM-1320
            errors.Add(new("/upload", "wrong-type", "Def_Err_Type", $"upload is {{ profile, maxFileMb }}; profile is one of: {string.Join(", ", OperationInvokeAction.UploadProfiles.Keys)}."));
        if (parameters?["get"] is { } getNode && (getNode is not System.Text.Json.Nodes.JsonValue gv || !gv.TryGetValue<bool>(out _)))   // SCRUM-1324 (G-DL)
            errors.Add(new("/get", "wrong-type", "Def_Err_Type", "get is true or false: true lets a link run a function that only answers a file (INamedDownload) by GET."));
        if (parameters?["guard"] is { } guardNode)
        {
            if (guardNode is not JsonObject g) errors.Add(new("/guard", "wrong-guard", "Def_Err_Type", "guard is an object: { resource, action, resourceId, mode }."));
            else
            {
                foreach (var key in g.Select(kv => kv.Key).Where(k => k is not ("resource" or "action" or "resourceId" or "mode")))
                    errors.Add(new("/guard/" + key, "unknown-parameter", "Def_Err_UnknownField", $"'{key}' is not a guard setting (resource, action, resourceId, mode)."));
                if (string.IsNullOrWhiteSpace(EntityJson.Str(g["resource"])) || string.IsNullOrWhiteSpace(EntityJson.Str(g["action"])))
                    errors.Add(new("/guard", "wrong-guard", "Def_Err_Required", "A guard names the resource and the action of the access decision (for example Production and Approve)."));
                if (g["resourceId"] is not null && !IsSource(EntityJson.Str(g["resourceId"]) ?? ""))
                    errors.Add(new("/guard/resourceId", "wrong-source", "Def_Err_Type", "A source is field:name, literal:text or context:employeeId|roles|userName|culture."));
                if (EntityJson.Str(g["mode"]) is { } mode && mode is not ("sod" or "strict"))
                    errors.Add(new("/guard/mode", "wrong-guard", "Def_Err_Type", "mode is sod (only a separation-of-duties refusal stops the action) or strict (anything but an explicit allow stops it)."));
            }
        }
        return errors;
    }

    /// <summary>
    /// SCRUM-1324 (G-DL): whether a GET may run the action <paramref name="action"/>: a <c>function.call</c> with <c>"get": true</c> whose function only reads and answers a file
    /// (<see cref="INamedDownload"/>, declared in its code). Every other action stays POST only.
    /// </summary>
    public static bool ServableByGet(JsonObject? action, IServiceProvider services)
        => action is not null && EntityJson.Str(action["handler"]) == HandlerKey && action["parameters"] is JsonObject p && p["get"] is JsonValue g && g.TryGetValue<bool>(out var get) && get
           && Find(services, p) is INamedDownload;

    /// <summary>The function the parameters name, among the registered ones of <paramref name="services"/>; null when there is none.</summary>
    private static INamedFunction? Find(IServiceProvider services, JsonObject? parameters)
        => EntityJson.Str(parameters?["function"]) is { } name ? services.GetServices<INamedFunction>().FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal)) : null;

    /// <summary>
    /// The input of the function: every posted value by its name, with the args over them; a context source reads <paramref name="context"/> (null: not read yet, its names are left out, as the
    /// permission of the gate never depends on them).
    /// </summary>
    private static Dictionary<string, object?> Input(ActionInvocation invocation, IReadOnlyDictionary<string, object?>? context)
    {
        var input = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal);
        foreach (var (arg, node) in invocation.Parameters?["args"] as JsonObject ?? [])
        {
            var source = EntityJson.Str(node) ?? "";
            if (source.StartsWith("literal:", StringComparison.Ordinal)) input[arg] = source[8..];
            else if (source.StartsWith("context:", StringComparison.Ordinal)) { if (context is not null) input[arg] = EntityJson.Show(context.GetValueOrDefault(source[8..])); }
            else if (source.StartsWith("field:", StringComparison.Ordinal)) input[arg] = invocation.Values.GetValueOrDefault(source[6..]);
        }
        return input;
    }

    /// <summary>Whether the caller may run the function: it declares its permission (<see cref="ICodePermission"/>) and the roles hold it. The one check of the gate and the run.</summary>
    private static async Task<bool> MayRunAsync(IServiceProvider services, INamedFunction function, IReadOnlyDictionary<string, object?> input, IReadOnlyCollection<string> roles, CancellationToken ct)
        => function is ICodePermission declared && await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(declared.Permission(input), roles, ct);

    /// <summary>The gate of the run (SCRUM-1283): the function's own permission; true when the parameters name no registered function (refused as not set up).</summary>
    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        return Find(scope.ServiceProvider, invocation.Parameters) is not { } function
               || await MayRunAsync(scope.ServiceProvider, function, Input(invocation, null), invocation.Roles, ct);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (Find(services, invocation.Parameters) is not { } function) return ActionOutcome.Refused(NotSetUp);
        if (!await MayRunAsync(services, function, Input(invocation, null), invocation.Roles, ct)) return ActionOutcome.Refused(MayNot);

        var db = services.GetRequiredService<PEMSDbContext>();
        var identity = invocation.UserName is null ? null : await db.Users.Where(u => u.UserName == invocation.UserName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync(ct);
        var employeeId = identity?.EmployeeId;
        var disciplineId = employeeId is null ? null : await db.Employees.Where(e => e.EmployeeId == employeeId).Select(e => (int?)e.DisciplineId).FirstOrDefaultAsync(ct);
        var context = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["employeeId"] = employeeId, ["roles"] = invocation.Roles.ToList(), ["userName"] = invocation.UserName, ["culture"] = invocation.Culture, ["userId"] = identity?.Id,
            ["disciplineId"] = disciplineId, ["ip"] = invocation.IpAddress, ["userAgent"] = invocation.UserAgent
        };

        if (invocation.Parameters?["guard"] is JsonObject guard
            && await OperationInvokeAction.EvaluateGuardAsync(services, guard, invocation, context, identity?.Id, ct) is { } refusal) return refusal;

        var input = Input(invocation, context);
        if (await FilesAsync(services, invocation, input, ct) is { } fileRefusal) return fileRefusal;
        var call = new NamedFunctionCall("", 0, input, "call", null, "", invocation.UserName, invocation.Roles, services);
        NamedFunctionResult result;
        try { result = await function.RunAsync(call, ct); }
        catch (NamedArgException e) { return ActionOutcome.Refused(e.Text); }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or DbUpdateConcurrencyException || e.GetType() == typeof(Exception))
        {
            return ActionOutcome.Refused(TranslatableText.Literal(e.Message));   // a business rule thrown by the function is shown, as operation.invoke showed it; a crash is not
        }

        var message = Text(result);
        if (result.Ok && result.File is { } produced)   // SCRUM-1324 (G-DL): a document or an export the function produced is sent to the user
            return ActionOutcome.Download(new FileResult(produced.Bytes, produced.FileName, produced.ContentType, produced.Inline), message);
        return result.Ok
            ? ActionOutcome.Done(message, returned: result.Returned)
            : ActionOutcome.Refused(message ?? Msg("The operation was refused.", "عملیات پذیرفته نشد."));
    }

    /// <summary>
    /// SCRUM-1320: the file:field arguments: each file chosen in its field, checked by the upload guard with the action's upload profile and size, read into the input as a
    /// <see cref="NamedFunctionFile"/> (a field with no file leaves the argument out); a refusal names the field.
    /// </summary>
    private static async Task<ActionOutcome?> FilesAsync(IServiceProvider services, ActionInvocation invocation, Dictionary<string, object?> input, CancellationToken ct)
    {
        foreach (var (arg, node) in invocation.Parameters?["args"] as JsonObject ?? [])
        {
            var source = EntityJson.Str(node) ?? "";
            if (!source.StartsWith("file:", StringComparison.Ordinal)) continue;
            input.Remove(arg);
            var field = source[5..];
            if ((invocation.Files ?? []).FirstOrDefault(f => f.Field == field && f.Length > 0) is not { } chosen) continue;
            var upload = invocation.Parameters?["upload"] as JsonObject;
            var guard = services.GetService<IUploadGuard>();
            if (guard is null || upload is null || !OperationInvokeAction.UploadProfiles.TryGetValue(EntityJson.Str(upload["profile"]) ?? "", out var profile)) return ActionOutcome.Refused(NotSetUp);
            var limitMb = upload["maxFileMb"] is JsonValue lv && lv.TryGetValue<int>(out var mb) ? mb : 0;
            if (limitMb > 0 && chosen.Length > limitMb * 1024L * 1024L)
                return ActionOutcome.Refused(field, Msg($"File {chosen.FileName} is larger than {limitMb} MB.", $"حجم فایل {chosen.FileName} بیش از {limitMb} مگابایت است."));
            var check = await guard.CheckAsync(profile, chosen.FileName, chosen.ContentType, chosen.Length, chosen.Open, ct);
            if (!check.Ok) return ActionOutcome.Refused(field, Msg($"File {chosen.FileName} was refused ({check.Error}).", $"فایل {chosen.FileName} رد شد ({check.Error})."));
            await using var stream = chosen.Open();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            input[arg] = new NamedFunctionFile(field, chosen.FileName, buffer.ToArray());
        }
        return null;
    }

    /// <summary>The reasons of an answer as one text: both languages, or the one given in both places; null when it gives none.</summary>
    private static TranslatableText? Text(NamedFunctionResult result)
        => result.ReasonEn is null && result.ReasonFa is null ? null : Msg(result.ReasonEn ?? result.ReasonFa!, result.ReasonFa ?? result.ReasonEn!);
}
