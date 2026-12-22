using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): the access-control decision and the access event as steps of action.steps, so an action made of record steps keeps what the `guard` of operation.invoke and
// function.call gave an action that called a service.
//   { "handler": "access.check", "parameters": { "resource": "Shop", "action": "Approve", "mode": "strict", "sod": { "fa": "...", "en": "..." }, "denied": { "fa": "...", "en": "..." } },
//     "values": { "resourceId": "field:id" } }
//   { "handler": "access.record", "parameters": { "resource": "Shop", "action": "Edit", "reason": "Edited the order" }, "values": { "resourceId": "step:order.id" } }
// access.check asks IAccessControlService.AuthorizeAsync for the signed-in user (permission, scope, policy and separation of duties; the service writes its own audit row). mode "sod"
// (default) stops only a separation-of-duties refusal; mode "strict" stops everything except an explicit allow, and a user who cannot be identified. `sod` and `denied` are the two refusal
// texts (defaults: the texts of the guard). Without a resourceId the decision is about the resource as a whole (a create).
// access.record writes one Allow event of the signed-in user for the record: the row a separation-of-duties policy reads later (who created it, who edited it). A user who cannot be
// identified writes nothing (the event could not be attributed). resource, action and reason are data of the definition; the engine names no module.

/// <summary>The shared parts of the two access steps.</summary>
internal static class AccessSteps
{
    public const string ResourceIdValue = "resourceId";

    public static void Named(JsonObject? parameters, HashSet<string> known, List<DefinitionFieldError> errors)
    {
        foreach (var key in (parameters ?? []).Select(p => p.Key).Where(k => !known.Contains(k)))
            errors.Add(new("/" + key, "unknown-parameter", "Def_Err_UnknownField", $"'{key}' is not a setting of this step ({string.Join(", ", known)})."));
        foreach (var name in new[] { "resource", "action" })
            if (EntityJson.Str(parameters?[name]) is not { Length: > 0 and <= 100 } text || !text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
                errors.Add(new("/" + name, "required", "Def_Err_Required", $"{name} is the {name} name of the access decision (letters and digits, at most 100)."));
    }

    public static TranslatableText? Text(JsonNode? node) => node is JsonObject ? node.Deserialize<TranslatableText>(PemsJson.Options) : null;

    public static async Task<int?> UserIdAsync(PEMSDbContext db, string? userName, CancellationToken ct)
        => string.IsNullOrWhiteSpace(userName) ? null : await db.Users.Where(u => u.UserName == userName).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);

    public static string? ResourceId(ActionInvocation invocation) => invocation.Values.GetValueOrDefault(ResourceIdValue) is { } id && !string.IsNullOrWhiteSpace(id) ? id.Trim() : null;
}

public sealed class AccessCheckAction(IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "access.check";
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal) { "resource", "action", "mode", "sod", "denied" };

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        AccessSteps.Named(parameters, Known, errors);
        if (parameters?["mode"] is { } mode && EntityJson.Str(mode) is not ("sod" or "strict"))
            errors.Add(new("/mode", "wrong-type", "Def_Err_Type", "mode is sod (only a separation-of-duties refusal stops the step) or strict (anything but an explicit allow stops it)."));
        foreach (var name in new[] { "sod", "denied" })
            if (parameters?[name] is { } text && !KindChecks.IsText(text)) errors.Add(new("/" + name, "wrong-type", "Def_Err_Type", name + " is a text in fa and en."));
        return errors;
    }

    /// <summary>The refusal of a decision, or null when the step goes on. Pure, so the rule is tested without a database.</summary>
    public static TranslatableText? Refusal(AccessDecision? decision, bool strict, TranslatableText? sod, TranslatableText? denied)
    {
        var refused = denied ?? TranslatableText.Of(("en", "You may not do this."), ("fa", "اجازه‌ی انجام این کار را ندارید."));
        if (decision is null) return strict ? refused : null;
        if (!decision.Allowed && decision.Reason == AccessDecisionReason.DeniedBySoD)
            return sod ?? (string.IsNullOrWhiteSpace(decision.Detail)
                ? TranslatableText.Of(("en", "Under the separation-of-duties policy you may not do this."), ("fa", "طبق سیاست تفکیک وظایف، این اقدام برای شما مجاز نیست."))
                : TranslatableText.Literal(decision.Detail));
        return strict && !(decision.Allowed && decision.Reason == AccessDecisionReason.Allow) ? refused : null;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        var access = services.GetRequiredService<IAccessControlService>();
        var resource = EntityJson.Str(invocation.Parameters?["resource"]) ?? "";
        var action = EntityJson.Str(invocation.Parameters?["action"]) ?? "";
        var strict = EntityJson.Str(invocation.Parameters?["mode"]) == "strict";
        var sod = AccessSteps.Text(invocation.Parameters?["sod"]);
        var denied = AccessSteps.Text(invocation.Parameters?["denied"]);
        var resourceId = AccessSteps.ResourceId(invocation);

        var userId = await AccessSteps.UserIdAsync(services.GetRequiredService<PEMSDbContext>(), invocation.UserName, ct);
        if (userId is null)
        {
            if (!strict) return ActionOutcome.Done(null, null, new Dictionary<string, string?>());
            try { await access.RecordDenialAsync(null, resource, action, resourceId, invocation.IpAddress, AccessDecisionReason.DeniedByPolicy, "The signed-in user could not be identified."); }
            catch (Exception) { /* a failure to audit never becomes an allow */ }
            return ActionOutcome.Refused(Refusal(null, true, sod, denied)!);
        }

        AccessDecision? decision;
        try
        {
            decision = await access.AuthorizeAsync(new AccessControlRequest { UserId = userId.Value, ResourceName = resource, ActionName = action, ResourceId = resourceId, IpAddress = invocation.IpAddress });
        }
        catch (Exception e) when (strict && e is not OperationCanceledException) { decision = null; }

        return Refusal(decision, strict, sod, denied) is { } refusal
            ? ActionOutcome.Refused(refusal)
            : ActionOutcome.Done(null, null, new Dictionary<string, string?>());
    }
}

public sealed class AccessRecordAction(IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "access.record";
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal) { "resource", "action", "reason" };

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        AccessSteps.Named(parameters, Known, errors);
        if (parameters?["reason"] is { } reason && EntityJson.Str(reason) is not { Length: > 0 and <= 500 })
            errors.Add(new("/reason", "wrong-type", "Def_Err_Type", "reason is the text kept with the event (at most 500 characters)."));
        return errors;
    }

    /// <summary>The event row of an allowed act of <paramref name="userId"/> on the record. Pure.</summary>
    public static AuthorizationAuditLog Event(int userId, string resource, string action, string resourceId, string? reason, string? ipAddress, DateTime now) => new()
    {
        UserId = userId, ResourceName = resource, ActionName = action, ResourceId = resourceId, Decision = AccessDecisionReason.Allow.ToString(), Reason = reason, IpAddress = ipAddress, Timestamp = now,
    };

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (AccessSteps.ResourceId(invocation) is not { } resourceId)
            return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        // without a known user the event cannot be attributed (a separation-of-duties policy reads the user id)
        if (await AccessSteps.UserIdAsync(db, invocation.UserName, ct) is { } userId)
        {
            db.AuthorizationAuditLogs.Add(Event(userId, EntityJson.Str(invocation.Parameters?["resource"]) ?? "", EntityJson.Str(invocation.Parameters?["action"]) ?? "", resourceId,
                EntityJson.Str(invocation.Parameters?["reason"]), invocation.IpAddress, DateTime.Now));
            await db.SaveChangesAsync(ct);
        }
        return ActionOutcome.Done(null, null, new Dictionary<string, string?>());
    }
}
