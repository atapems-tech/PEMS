using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Services;

/// <summary><see cref="IBreakGlassService"/>: the 15 minutes of the request file and the optional token of the vendor.</summary>
public class BreakGlassService : IBreakGlassService
{
    /// <summary>Who the audit log names: an operator with access to the server's file system, as nobody is signed in.</summary>
    public const string ServerOperatorActor = "server-operator";
    public const string VendorTokenActor = "vendor-token";

    private readonly PEMSDbContext _ctx;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IRecoveryEventService _events;
    private readonly BreakGlassOptions _options;
    private readonly ILogger _log;

    public BreakGlassService(PEMSDbContext ctx, UserManager<ApplicationUser> users, IRecoveryEventService events, BreakGlassOptions options,
        ILoggerFactory? loggerFactory = null)
    {
        _ctx = ctx;
        _users = users;
        _events = events;
        _options = options;
        _log = loggerFactory?.CreateLogger("PEMS.Security") ?? NullLogger.Instance;
    }

    private string RequestFilePath => Path.Combine(_options.RequestFolder, BreakGlassRules.RequestFileName);

    private bool VendorTokenAccepted => _options.VendorRecoveryEnabled
        && !string.IsNullOrWhiteSpace(_options.VendorPublicKey) && !string.IsNullOrWhiteSpace(_options.MachineFingerprint);

    public BreakGlassWindow GetWindow()
    {
        var file = new FileInfo(RequestFilePath);
        if (!file.Exists) return new BreakGlassWindow { VendorTokenAccepted = VendorTokenAccepted };

        var start = BreakGlassRules.WindowStart(file.CreationTimeUtc, file.LastWriteTimeUtc);
        if (BreakGlassRules.IsWithinWindow(start, Clock.UtcNow, _options.WindowMinutes))
            return new BreakGlassWindow { IsOpen = true, ExpiresAtUtc = start.AddMinutes(_options.WindowMinutes), VendorTokenAccepted = VendorTokenAccepted };

        // too old: the file is deleted, so it cannot open the window again
        DeleteRequestFile("expired");
        return new BreakGlassWindow { VendorTokenAccepted = VendorTokenAccepted };
    }

    public async Task<IReadOnlyList<BreakGlassAdminDto>> GetAdminsAsync(CancellationToken ct = default)
    {
        var roleId = await _ctx.Roles.Where(r => r.Name == SystemRoles.SystemAdmin).Select(r => (int?)r.Id).FirstOrDefaultAsync(ct);
        if (roleId == null) return Array.Empty<BreakGlassAdminDto>();

        var inRole = _ctx.UserRoles.Where(ur => ur.RoleId == roleId.Value).Select(ur => ur.UserId);
        return await _ctx.Users.AsNoTracking().Where(u => u.IsActive && inRole.Contains(u.Id)).OrderBy(u => u.UserName)
            .Select(u => new BreakGlassAdminDto { UserId = u.Id, UserName = u.UserName ?? string.Empty, FullName = u.FullName })
            .ToListAsync(ct);
    }

    public async Task<BreakGlassResetResult> ResetAsync(int targetUserId, string? vendorToken, string? ipAddress, CancellationToken ct = default)
    {
        var target = await _users.FindByIdAsync(targetUserId.ToString());
        var window = GetWindow();

        // the way in: an open request file, else the vendor's token (when switched on and valid)
        var byToken = !window.IsOpen && !string.IsNullOrWhiteSpace(vendorToken) && window.VendorTokenAccepted;
        var method = byToken ? RecoveryMethods.VendorToken : RecoveryMethods.BreakGlass;
        var attempt = Attempt(method, targetUserId, target, ipAddress);
        async Task<BreakGlassResetResult> Refused(string reason, BreakGlassResetStatus status, string? userName = null)
        {
            await _events.RecordFailureAsync(attempt, reason, ct);
            return new BreakGlassResetResult { Status = status, TargetUserName = userName };
        }

        if (!window.IsOpen && !byToken) return await Refused(RecoveryFailureReasons.WindowClosed, BreakGlassResetStatus.WindowClosed);
        VendorTokenPayload? token = null;
        if (byToken && !IsUnusedToken(vendorToken, out token)) return await Refused(RecoveryFailureReasons.TokenInvalid, BreakGlassResetStatus.TokenInvalid);
        if (target is not { IsActive: true }) return await Refused(RecoveryFailureReasons.UnknownTarget, BreakGlassResetStatus.TargetNotFound);
        if (!await _users.IsInRoleAsync(target, SystemRoles.SystemAdmin))
            return await Refused(RecoveryFailureReasons.TargetNotAdmin, BreakGlassResetStatus.TargetNotAdmin, target.UserName);

        // once only: marked as used before the password changes, so two requests at once cannot both succeed
        if (!ConsumeOnce(method, token)) return await Refused(RecoveryFailureReasons.WindowClosed, BreakGlassResetStatus.WindowClosed);

        var temporaryPassword = AdminAccountRules.GenerateTemporaryPassword();
        var resetToken = await _users.GeneratePasswordResetTokenAsync(target);
        var reset = await _users.ResetPasswordAsync(target, resetToken, temporaryPassword);
        if (!reset.Succeeded) return await Refused(RecoveryFailureReasons.PasswordRejected, BreakGlassResetStatus.PasswordRejected, target.UserName);

        try
        {
            target.MustChangePassword = true;
            target.TemporaryPasswordExpiresAt = AdminAccountRules.ExpiryFrom(Clock.UtcNow);
            await AdminMfaReset.ApplyAsync(_ctx, _users, target, ct);
            await _events.CompleteSuccessAsync(attempt with { TargetUserName = target.UserName }, ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DbUpdateException)
        {
            _log.LogError(ex, "Break-glass reset of administrator {UserId} did not complete", target.Id);
            return new BreakGlassResetResult { Status = BreakGlassResetStatus.AuditFailed, TargetUserName = target.UserName };
        }

        return new BreakGlassResetResult
        {
            Status = BreakGlassResetStatus.Success,
            TemporaryPassword = temporaryPassword,
            ExpiresAtUtc = target.TemporaryPasswordExpiresAt,
            TargetUserName = target.UserName
        };
    }

    /// <summary>Whether the vendor token is valid and was not used on this server before.</summary>
    private bool IsUnusedToken(string? vendorToken, out VendorTokenPayload? token)
    {
        var status = VendorRecoveryTokenRules.Validate(vendorToken, _options, Clock.UtcNow, out token);
        var alreadyUsed = status == VendorTokenStatus.Valid && File.Exists(UsedMarkerPath(token!.Jti));
        if (status == VendorTokenStatus.Valid && !alreadyUsed) return true;
        _log.LogWarning("Vendor recovery token rejected: {Status}", alreadyUsed ? "AlreadyUsed" : status.ToString());
        return false;
    }

    public async Task RecordBlockedNetworkAsync(string? ipAddress, CancellationToken ct = default)
    {
        if (!GetWindow().IsOpen) return;
        await _events.RecordFailureAsync(new RecoveryAttempt(RecoveryMethods.BreakGlass, null, null, null, ServerOperatorActor, ipAddress),
            RecoveryFailureReasons.NetworkNotAllowed, ct);
    }

    private bool ConsumeOnce(string method, VendorTokenPayload? token)
    {
        if (method == RecoveryMethods.VendorToken)
        {
            try
            {
                Directory.CreateDirectory(_options.RequestFolder);
                using var _ = new FileStream(UsedMarkerPath(token!.Jti), FileMode.CreateNew, FileAccess.Write);
                return true;
            }
            catch (IOException) { return false; }
        }

        // deleting the request file closes the window; only the first request that succeeds gets to delete it
        try
        {
            var claimed = RequestFilePath + "." + Guid.NewGuid().ToString("N") + ".used";
            File.Move(RequestFilePath, claimed);
            File.Delete(claimed);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void DeleteRequestFile(string reason)
    {
        try
        {
            File.Delete(RequestFilePath);
            _log.LogInformation("Break-glass request file removed ({Reason})", reason);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Could not remove the break-glass request file ({Reason})", reason);
        }
    }

    private string UsedMarkerPath(string jti) => Path.Combine(_options.RequestFolder, VendorRecoveryTokenRules.UsedMarkerFileName(jti));

    private static RecoveryAttempt Attempt(string method, int targetUserId, ApplicationUser? target, string? ip) =>
        new(method, target?.Id ?? targetUserId, target?.UserName, null,
            method == RecoveryMethods.VendorToken ? VendorTokenActor : ServerOperatorActor, ip);
}
