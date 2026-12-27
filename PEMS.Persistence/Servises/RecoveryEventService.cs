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
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>پیاده‌سازی <see cref="IRecoveryEventService"/>: ممیزی + ابطال نشست + اعلان مشترک برای هر سه مسیر بازیابی حساب مدیر.</summary>
public class RecoveryEventService : IRecoveryEventService
{
    public const string SecurityEventsUrl = "/Admin/SecurityEvents";
    public const string UsersUrl = "/p/users";
    public const string NotificationRelatedType = "SecurityEvent";

    private static readonly Dictionary<string, TranslatableText> Labels = new(StringComparer.Ordinal)
    {
        [RecoveryMethods.SecondAdminReset] = TranslatableText.Of(("en", "reset by another administrator"), ("fa", "ریست توسط مدیر دیگر")),
        [RecoveryMethods.RecoveryCode] = TranslatableText.Of(("en", "recovery code"), ("fa", "کد بازیابی")),
        [RecoveryMethods.BreakGlass] = TranslatableText.Of(("en", "break-glass on the server"), ("fa", "دسترسی اضطراری روی سرور")),
        [RecoveryMethods.VendorToken] = TranslatableText.Of(("en", "vendor token"), ("fa", "توکن فروشنده")),
        [RecoveryMethods.AdminConsole] = TranslatableText.Of(("en", "edit of the user by an administrator"), ("fa", "ویرایش کاربر در پنل مدیریت")),
        [RecoveryMethods.ForgotPassword] = TranslatableText.Of(("en", "request on the page of the forgotten password"),
            ("fa", "درخواست از صفحه‌ی فراموشی گذرواژه")),
    };

    /// <summary>The name of a method in both languages, for a notification; an unknown method is shown as it is.</summary>
    public static TranslatableText Label(string method) => Labels.GetValueOrDefault(method) ?? TranslatableText.Literal(method);

    private readonly PEMSDbContext _ctx;
    private readonly UserManager<ApplicationUser> _users;
    private readonly INotificationService? _notifications;
    private readonly ILogger _log;
    private readonly TimeProvider _clock;

    public RecoveryEventService(PEMSDbContext ctx, UserManager<ApplicationUser> users,
        INotificationService? notifications = null, ILoggerFactory? loggerFactory = null, TimeProvider? clock = null)
    {
        _ctx = ctx;
        _users = users;
        _notifications = notifications;
        _log = loggerFactory?.CreateLogger("PEMS.Security") ?? NullLogger.Instance;
        _clock = clock ?? TimeProvider.System;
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
            throw new InvalidOperationException(T("حسابی که باید بازیابی شود وجود ندارد.", "Recovery target account does not exist."));
        }

        if (!await _users.IsInRoleAsync(target, SystemRoles.SystemAdmin))
        {
            await RecordFailureAsync(attempt, RecoveryFailureReasons.TargetNotAdmin, ct);
            throw new InvalidOperationException(T("حسابی که باید بازیابی شود حساب مدیر نیست.", "Recovery target is not an administrator account."));
        }

        // ۱) ابطال نشست‌ها پیش از ثبت موفقیت: SecurityStampValidator همه‌ی کوکی‌ها (از جمله «مرا به خاطر بسپار») را در بازه‌ی بعدی بررسی (حداکثر ۱ دقیقه)
        // رد می‌کند.
        var revoke = await _users.UpdateSecurityStampAsync(target);
        if (!revoke.Succeeded)
        {
            await RecordFailureAsync(attempt with { TargetUserName = target.UserName }, RecoveryFailureReasons.SessionRevocationFailed, ct);
            throw new InvalidOperationException(T("نشست‌های حساب بازیابی‌شده بسته نشد.", "Could not revoke the sessions of the recovered account."));
        }

        // ۲) رکورد ممیزی (اجباری: اگر ذخیره نشود، استثنا به فراخواننده می‌رسد)
        var ev = NewEvent(attempt with { TargetUserName = target.UserName }, RecoveryResults.Success, null);
        _ctx.SecurityEvents.Add(ev);
        await _ctx.SaveChangesAsync(ct);

        // ۳) اعلان به همه‌ی مدیران فعال (بهترین‌تلاش)
        string Method(string language) => Label(ev.Method).Resolve(CultureInfo.GetCultureInfo(language));
        var notified = await NotifyAdminsAsync(ev, TranslatableText.Of(("en", "Recovery of an administrator account"), ("fa", "بازیابی حساب مدیر")),
            TranslatableText.Of(("en", $"The administrator account \"{ev.TargetUserName}\" was recovered ({Method("en")}) and all its sessions were closed."),
                ("fa", $"حساب مدیر «{ev.TargetUserName}» با روش «{Method("fa")}» بازیابی شد و همه‌ی نشست‌های آن بسته شد.")), SecurityEventsUrl, ct);

        // ۴) لاگ ساخت‌یافته (مبنای ارسال به SIEM در SCRUM-212)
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
        var since = _clock.GetUtcNow().UtcDateTime - HelpAgainAfter;
        if (await _ctx.SecurityEvents.AnyAsync(e => e.EventType == RecoveryEventTypes.PasswordHelp && e.TargetUserId == user.Id && e.OccurredAtUtc > since, ct))
            return 0;

        var ev = NewEvent(new RecoveryAttempt(RecoveryMethods.ForgotPassword, user.Id, user.UserName, null, null, ipAddress), RecoveryResults.Success, null,
            RecoveryEventTypes.PasswordHelp);
        _ctx.SecurityEvents.Add(ev);
        await _ctx.SaveChangesAsync(ct);
        return await NotifyAdminsAsync(ev, TranslatableText.Of(("en", "Help with a forgotten password"), ("fa", "درخواست کمک برای گذرواژه")),
            TranslatableText.Of(("en", $"The user \"{user.UserName}\" forgot the password and asks for help."),
                ("fa", $"کاربر «{user.UserName}» گذرواژه‌ی خود را فراموش کرده و کمک می‌خواهد.")), UsersUrl, ct);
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
        OccurredAtUtc = _clock.GetUtcNow().UtcDateTime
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
                // شکست اعلان نباید ریست انجام‌شده را برگرداند؛ فقط لاگ می‌شود.
                _log.LogError(ex, "Notification to administrator {AdminId} failed for security event {EventId}", admin.Id, ev.SecurityEventId);
            }
        }
        return sent;
    }
}
