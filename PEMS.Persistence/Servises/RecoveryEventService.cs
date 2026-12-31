using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Services;

/// <summary><see cref="IRecoveryEventService"/>: audit, ending the sessions and the notification, shared by the three ways of administrator recovery.</summary>
public class RecoveryEventService : IRecoveryEventService
{
    public const string SecurityEventsUrl = "/p/security-events";
    public const string UsersUrl = "/p/users";
    public const string NotificationRelatedType = "SecurityEvent";

    /// <summary>The name of a method in both languages, for a notification; an unknown method is shown as it is.</summary>
    public static TranslatableText Label(string method) => DefaultTexts.Find("recovery.method." + method) ?? TranslatableText.Literal(method);

    private readonly PEMSDbContext _ctx;
    private readonly UserManager<ApplicationUser> _users;
    private readonly INotificationService? _notifications;
    private readonly ILogger _log;

    public RecoveryEventService(PEMSDbContext ctx, UserManager<ApplicationUser> users,
        INotificationService? notifications = null, ILoggerFactory? loggerFactory = null)
    {
        _ctx = ctx;
        _users = users;
        _notifications = notifications;
        _log = loggerFactory?.CreateLogger("PEMS.Security") ?? NullLogger.Instance;
    }

    public async Task<RecoveryOutcome> CompleteSuccessAsync(RecoveryAttempt attempt, CancellationToken ct = default)
    {
        if (!RecoveryMethods.IsKnown(attempt.Method))
            throw new ArgumentException("Unknown recovery method.", nameof(attempt));
        if (attempt.TargetUserId is null)
            throw new ArgumentException("A successful recovery needs a target account.", nameof(attempt));

        var target = await _users.FindByIdAsync(attempt.TargetUserId.Value.ToString());
        if (target == null)
        {
            await RecordFailureAsync(attempt, RecoveryFailureReasons.UnknownTarget, ct);
            throw new InvalidOperationException(Say("recovery.targetUnknown"));
        }

        if (!await _users.IsInRoleAsync(target, SystemRoles.SystemAdmin))
        {
            await RecordFailureAsync(attempt, RecoveryFailureReasons.TargetNotAdmin, ct);
            throw new InvalidOperationException(Say("recovery.targetNotAdministrator"));
        }

        var revoke = await _users.UpdateSecurityStampAsync(target);
        if (!revoke.Succeeded)
        {
            await RecordFailureAsync(attempt with { TargetUserName = target.UserName }, RecoveryFailureReasons.SessionRevocationFailed, ct);
            throw new InvalidOperationException(Say("recovery.sessionsNotRevoked"));
        }

        var ev = NewEvent(attempt with { TargetUserName = target.UserName }, RecoveryResults.Success, null);
        _ctx.SecurityEvents.Add(ev);
        await _ctx.SaveChangesAsync(ct);

        var notified = await NotifyAdminsAsync(ev, DefaultTexts.Text("recovery.accountTitle"),
            DefaultTexts.Format("recovery.accountRecovered", ev.TargetUserName, Label(ev.Method)), SecurityEventsUrl, ct);

        _log.LogInformation(
            "SecurityEvent {EventType} {Result} method={Method} actor={Actor} target={Target} ip={Ip} id={EventId}",
            ev.EventType, ev.Result, ev.Method, ev.ActorUserName ?? "-", ev.TargetUserName ?? "-", ev.IpAddress ?? "-", ev.SecurityEventId);

        return new RecoveryOutcome { SecurityEventId = ev.SecurityEventId, AdminsNotified = notified };
    }

    public async Task<int> RecordFailureAsync(RecoveryAttempt attempt, string reason, CancellationToken ct = default)
    {
        var ev = NewEvent(attempt, RecoveryResults.Failure, RecoveryFailureReasons.Normalize(reason));
        _ctx.SecurityEvents.Add(ev);
        await _ctx.SaveChangesAsync(ct);

        _log.LogWarning(
            "SecurityEvent {EventType} {Result} method={Method} reason={Reason} actor={Actor} target={Target} ip={Ip} id={EventId}",
            ev.EventType, ev.Result, ev.Method, ev.FailureReason, ev.ActorUserName ?? "-", ev.TargetUserName ?? "-", ev.IpAddress ?? "-", ev.SecurityEventId);

        return ev.SecurityEventId;
    }

    /// <summary>One account is told about once in this time, so the page cannot be used to flood the administrators.</summary>
    public static readonly TimeSpan HelpAgainAfter = TimeSpan.FromHours(1);

    public async Task<int> RequestPasswordHelpAsync(string? email, string? ipAddress, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email) || await _users.FindByEmailAsync(email.Trim()) is not { IsActive: true } user) return 0;
        var since = Clock.UtcNow - HelpAgainAfter;
        if (await _ctx.SecurityEvents.AnyAsync(e => e.EventType == RecoveryEventTypes.PasswordHelp && e.TargetUserId == user.Id && e.OccurredAtUtc > since, ct))
            return 0;

        var ev = NewEvent(new RecoveryAttempt(RecoveryMethods.ForgotPassword, user.Id, user.UserName, null, null, ipAddress), RecoveryResults.Success, null,
            RecoveryEventTypes.PasswordHelp);
        _ctx.SecurityEvents.Add(ev);
        await _ctx.SaveChangesAsync(ct);
        return await NotifyAdminsAsync(ev, DefaultTexts.Text("recovery.helpTitle"),
            DefaultTexts.Format("recovery.helpAsked", user.UserName), UsersUrl, ct);
    }

    private SecurityEvent NewEvent(RecoveryAttempt a, string result, string? reason, string type = RecoveryEventTypes.AdminRecovery) => new()
    {
        EventType = type,
        Method = RecoveryMethods.IsKnown(a.Method) ? a.Method : "Unknown",
        Result = result,
        FailureReason = reason,
        ActorUserId = a.ActorUserId,
        ActorUserName = RecoveryEventRules.Trim(a.ActorUserName, RecoveryEventRules.MaxNameLength),
        TargetUserId = a.TargetUserId,
        TargetUserName = RecoveryEventRules.Trim(a.TargetUserName, RecoveryEventRules.MaxNameLength),
        IpAddress = RecoveryEventRules.NormalizeIp(a.IpAddress),
        OccurredAtUtc = Clock.UtcNow
    };

    private async Task<int> NotifyAdminsAsync(SecurityEvent ev, TranslatableText title, TranslatableText message, string url, CancellationToken ct)
    {
        if (_notifications == null) return 0;

        IList<ApplicationUser> admins;
        try { admins = await _users.GetUsersInRoleAsync(SystemRoles.SystemAdmin); }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not load administrators to notify about security event {EventId}", ev.SecurityEventId);
            return 0;
        }

        var (sent, culture) = (0, CultureInfo.CurrentUICulture);   // a notification is stored in the language of the page that caused it
        foreach (var admin in admins.Where(a => a.IsActive).DistinctBy(a => a.Id))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await _notifications.CreateAsync(admin.Id, title.Resolve(culture), message.Resolve(culture), url, NotificationRelatedType, ev.SecurityEventId);
                sent++;
            }
            catch (Exception ex)
            {
                // a failed notification must not undo the reset: it is only logged
                _log.LogError(ex, "Notification to administrator {AdminId} failed for security event {EventId}", admin.Id, ev.SecurityEventId);
            }
        }
        return sent;
    }
}
