using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Web.Definitions;

namespace PEMS.Web.Services;

/// <summary>The Admin Users pages as operations (the code of the former UsersController, without any view or request type). Every refusal is a resource key;
/// nothing here shows a page.</summary>
public sealed class UserAdminPageService(
    UserManager<ApplicationUser> users,
    RoleManager<ApplicationRole> roles,
    PEMSDbContext db,
    IUserAuthorizationSummaryService summary,
    IUserRoleAssignmentSynchronizer roleSync,
    IRecoveryEventService recoveryEvents,
    IAdminAccountService adminAccounts) : IUserAdminPageService
{
    private const int RecentAuditLogCount = 20;
    private const string LastAdminKey =
        "This is the last active administrator. It cannot be deactivated or removed from the SystemAdmin role. Create or activate another administrator first.";
    private const string CouldNotSaveKey = "The user could not be saved: {0}";
    private const string RoleNotSavedKey = "The role could not be saved: {0}";

    private static UserSaveResult Refuse(string key, string? detail = null) => new(false, key, detail);

    public async Task<List<UserFormRowDto>> UserOfAsync(int id)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user == null) return [];
        var names = await users.GetRolesAsync(user);
        return [new UserFormRowDto
        {
            Id = user.Id.ToString(), UserName = user.UserName ?? string.Empty, Email = user.Email
                ?? string.Empty, FullName = user.FullName, IsActive = user.IsActive,
            Roles = string.Join(",", names.Select(n => n + "|Member")), ExistingEmployeeId = user.EmployeeId?.ToString()
        }];
    }

    public async Task<List<UserSummaryRowDto>> SummaryAsync(int id)
    {
        var user = await users.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return [];
        var names = (await users.GetRolesAsync(user)).OrderBy(r => r).ToList();
        var employee = user.EmployeeId.HasValue
            ? await db.Employees.Where(e => e.EmployeeId == user.EmployeeId.Value)
                .Select(e => new { e.Position, e.DepartmentId, e.DisciplineId }).FirstOrDefaultAsync()
            : null;
        string department = string.Empty, discipline = string.Empty;
        if (employee != null)
        {
            if (employee.DepartmentId != 0) department = await db.Departments.Where(d => d.DepartmentId == employee.DepartmentId).Select(d => d.Name)
                .FirstOrDefaultAsync() ?? string.Empty;
            if (employee.DisciplineId != 0) discipline = await db.Disciplines.Where(d => d.DisciplineId == employee.DisciplineId).Select(d => d.Name)
                .FirstOrDefaultAsync() ?? string.Empty;
        }
        return [new UserSummaryRowDto
        {
            Id = user.Id, UserName = user.UserName ?? string.Empty, FullName = user.FullName, Email = user.Email ?? string.Empty, IsActive = user.IsActive,
            LockedOut = user.LockoutEnd.HasValue && user.LockoutEnd.Value > Clock.UtcNow, LastLoginDate = user.LastLoginDate,
                Roles = string.Join(", ", names),
            Department = department, Discipline = discipline, Position = employee?.Position ?? string.Empty, HasLinkedEmployee = user.EmployeeId.HasValue
        }];
    }

    public async Task<List<UserOptionRowDto>> RoleOptionsAsync() =>
        (await roles.Roles.OrderBy(r => r.Name).Select(r => r.Name!).ToListAsync()).Select(n => new UserOptionRowDto { Value = n, Label = n }).ToList();

    public async Task<List<UserSodRowDto>> SodRowsAsync(int id)
    {
        var user = await users.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return [];
        var names = (await users.GetRolesAsync(user)).OrderBy(r => r).ToList();
        return (await summary.GetSoDExposureForRolesAsync(names)).Select(s => new UserSodRowDto
        { PermissionA = s.PermissionAName, PermissionB = s.PermissionBName, Policy = s.PolicyDescription ?? string.Empty,
            UserHoldsBoth = s.UserHoldsBoth }).ToList();
    }

    public async Task<List<UserAuditRowDto>> AuditRowsAsync(int userId) =>
        await db.AuthorizationAuditLogs.Where(a => a.UserId == userId).OrderByDescending(a => a.Timestamp).Take(RecentAuditLogCount)
            .Select(a => new UserAuditRowDto { Timestamp = a.Timestamp, ResourceName = a.ResourceName, ActionName = a.ActionName, ResourceId = a.ResourceId,
                Decision = a.Decision, Reason = a.Reason, UserId = userId })
            .ToListAsync();

    private static List<string> RolesOf(string? cells) =>
        (cells ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.Split('|')[0]).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();

    private async Task<UserSaveResult?> ValidateEmployeeLinkAsync(UserSaveInput m, int? currentUserId)
    {
        if (m.ExistingEmployeeId.HasValue)
        {
            var emp = await db.Employees.AsNoTracking().Where(e => e.EmployeeId == m.ExistingEmployeeId.Value)
                .Select(e => new { e.EmployeeId, e.IsActive }).FirstOrDefaultAsync();
            if (emp == null) return Refuse("The selected employee does not exist.");
            if (!emp.IsActive) return Refuse("The selected employee is inactive.");
            if (await db.Users.AnyAsync(u => u.EmployeeId == emp.EmployeeId && (currentUserId == null || u.Id != currentUserId)))
                return Refuse("This employee is already linked to another user account.");
            return null;
        }
        if (!m.DepartmentId.HasValue) return null;
        if (!await db.Departments.AnyAsync(d => d.DepartmentId == m.DepartmentId.Value && d.IsActive)) return Refuse("Select a valid, active department.");
        if (!m.DisciplineId.HasValue || !await db.Disciplines.AnyAsync(d => d.DisciplineId == m.DisciplineId.Value && d.IsActive))
            return Refuse("A valid, active discipline is required to create an employee.");
        if (m.PositionId.HasValue)
        {
            var pos = await db.Positions.AsNoTracking().Where(p => p.PositionId == m.PositionId.Value).Select(p => new { p.IsActive }).FirstOrDefaultAsync();
            if (pos == null || !pos.IsActive) return Refuse("Select a valid, active position.");
            if (await db.EmployeeAssignments.AnyAsync(a => a.PositionId == m.PositionId.Value && a.IsActive))
                return Refuse("This position already has a holder.");
        }
        return null;
    }

    /// <summary>The Identity validators (user and password) run before any side effect, so no orphan employee is created and a resubmit does not repeat
    /// one.</summary>
    private async Task<UserSaveResult?> ValidateIdentityUpFrontAsync(UserSaveInput m, List<string> wantedRoles)
    {
        var probe = new ApplicationUser { UserName = m.UserName, Email = m.Email, FullName = m.FullName };
        foreach (var validator in users.UserValidators)
        {
            var r = await validator.ValidateAsync(users, probe);
            if (!r.Succeeded) return Refuse(CouldNotSaveKey, string.Join(" ", r.Errors.Select(e => e.Description)));
        }
        if (!string.IsNullOrWhiteSpace(m.Password))
            foreach (var validator in users.PasswordValidators)
            {
                var r = await validator.ValidateAsync(users, probe, m.Password);
                if (!r.Succeeded) return Refuse(CouldNotSaveKey, string.Join(" ", r.Errors.Select(e => e.Description)));
            }
        var known = await roles.Roles.Select(r => r.Name!).ToListAsync();
        var unknown = wantedRoles.Where(r => !known.Contains(r)).ToList();
        return unknown.Count > 0 ? Refuse("Unknown role(s): {0}", string.Join(", ", unknown)) : null;
    }

    private async Task<int> CreateEmployeeAsync(UserSaveInput m)
    {
        var parts = m.FullName.Trim().Split(' ', 2);
        string? title = m.PositionId.HasValue ? await db.Positions.Where(p => p.PositionId == m.PositionId.Value).Select(p => p.Title)
            .FirstOrDefaultAsync() : null;
        var employee = new PEMS.Domain.Entities.Employee
        {
            FirstName = parts.Length > 0 ? parts[0] : m.FullName, LastName = parts.Length > 1 ? parts[1] : string.Empty, Position = title, Email = m.Email,
            DepartmentId = m.DepartmentId!.Value, DisciplineId = m.DisciplineId!.Value, IsActive = true
        };
        db.Employees.Add(employee);
        // the position was checked with the other values (ValidateEmployeeLinkAsync: active and free); the row is the primary assignment by default
        if (m.PositionId.HasValue)
            db.EmployeeAssignments.Add(new PEMS.Domain.Entities.EmployeeAssignment { Employee = employee, PositionId = m.PositionId.Value,
                Notes = "Created from Administration/Users" });
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    public async Task<UserSaveResult> CreateAsync(UserSaveInput input)
    {
        var wanted = RolesOf(input.Roles);
        if (string.IsNullOrWhiteSpace(input.Password)) return Refuse("Password is required for a new user.");
        if (!input.ExistingEmployeeId.HasValue && !input.DepartmentId.HasValue)
            return Refuse("Select an existing employee or specify a department to create one.");
        var refusal = await ValidateEmployeeLinkAsync(input, null) ?? await ValidateIdentityUpFrontAsync(input, wanted);
        if (refusal != null) return refusal;

        return await TogetherAsync(() => WriteNewAsync(input, wanted));
    }

    /// <summary>The employee, the account, its roles and their mirror are kept together, or not at all when the account could not be saved.</summary>
    private async Task<UserSaveResult> TogetherAsync(Func<Task<UserSaveResult>> write)
    {
        static bool Kept(UserSaveResult r) => r.Error != CouldNotSaveKey;
        var saved = await RecordTransaction.RunAsync(db, write, Kept, CancellationToken.None);
        if (!Kept(saved)) db.ChangeTracker.Clear();
        return saved;
    }

    private static UserSaveResult Saved(IdentityResult result, string refusal = CouldNotSaveKey) => result.Succeeded ? new UserSaveResult(true, null)
        : Refuse(refusal, string.Join(" ", result.Errors.Select(e => e.Description)));

    private async Task<UserSaveResult> WriteNewAsync(UserSaveInput input, List<string> wanted)
    {
        var user = new ApplicationUser
        {
            UserName = input.UserName, Email = input.Email, EmailConfirmed = true, FullName = input.FullName, IsActive = input.IsActive,
            EmployeeId = input.ExistingEmployeeId ?? await CreateEmployeeAsync(input)
        };
        IdentityResult result;
        try { result = await users.CreateAsync(user, input.Password!); }
        catch (Exception ex) { result = IdentityResult.Failed(new IdentityError { Description = ex.GetBaseException().Message }); }
        if (result.Succeeded && wanted.Count > 0) result = await users.AddToRolesAsync(user, wanted);
        if (result.Succeeded) await roleSync.SyncAsync(user.Id);
        return Saved(result);
    }

    public async Task<UserSaveResult> UpdateAsync(UserSaveInput input, int actorId, string? actorName, string? ip)
    {
        var wanted = RolesOf(input.Roles);
        var refusal = await ValidateEmployeeLinkAsync(input, input.Id);
        if (refusal != null) return refusal;
        var user = await users.FindByIdAsync(input.Id.ToString());
        if (user == null) return Refuse("The account was not found.");

        // The last active administrator is neither deactivated nor taken out of SystemAdmin (the server decides, not the screen)
        if (await adminAccounts.WouldLeaveNoActiveAdminAsync(user.Id, input.IsActive,
            wanted.Contains(SystemRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase))) return Refuse(LastAdminKey);
        return await TogetherAsync(() => WriteChangesAsync(user, input, wanted, actorId, actorName, ip));
    }

    private async Task<UserSaveResult> WriteChangesAsync(ApplicationUser user, UserSaveInput input, List<string> wanted, int actorId, string? actorName,
        string? ip)
    {
        user.Email = input.Email;
        user.FullName = input.FullName;
        user.IsActive = input.IsActive;
        if (input.ExistingEmployeeId.HasValue) user.EmployeeId = input.ExistingEmployeeId.Value;
        else if (input.DepartmentId.HasValue) user.EmployeeId = await CreateEmployeeAsync(input);
        var saved = Saved(await users.UpdateAsync(user));
        if (!saved.Success) return saved;

        string? passwordError = null;
        if (!string.IsNullOrWhiteSpace(input.Password))
        {
            // The reset of an administrator's password has the audit, the session revocation and the notice of the recovery flow
            var targetIsAdmin = await users.IsInRoleAsync(user, SystemRoles.SystemAdmin);
            var attempt = new RecoveryAttempt(RecoveryMethods.AdminConsole, user.Id, user.UserName, actorId > 0 ? actorId : null, actorName, ip);
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var reset = await users.ResetPasswordAsync(user, token, input.Password);
            if (!reset.Succeeded)
            {
                passwordError = string.Join(", ", reset.Errors.Select(e => e.Description));
                if (targetIsAdmin) await recoveryEvents.RecordFailureAsync(attempt, RecoveryFailureReasons.PasswordRejected);
            }
            else if (targetIsAdmin)
            {
                try { await recoveryEvents.CompleteSuccessAsync(attempt); }
                catch (InvalidOperationException)
                {
                    passwordError =
                        Say("user.passwordChangedNotRecorded");
                }
            }
        }

        var current = await users.GetRolesAsync(user);
        var toRemove = current.Except(wanted).ToList();
        var toAdd = wanted.Except(current).ToList();
        var roleResult = toRemove.Count > 0 ? await users.RemoveFromRolesAsync(user, toRemove) : IdentityResult.Success;
        if (roleResult.Succeeded && toAdd.Count > 0) roleResult = await users.AddToRolesAsync(user, toAdd);
        await roleSync.SyncAsync(user.Id);          // a removed role must not keep giving access through its mirror

        if (!roleResult.Succeeded)
            return Refuse("User updated, but some role assignments failed: {0}",
            string.Join(", ", roleResult.Errors.Select(e => e.Description)) + (passwordError == null ? string.Empty : " / " + passwordError));
        if (passwordError != null) return Refuse("User updated, but the password was not changed: {0}", passwordError);
        return new UserSaveResult(true, null);
    }

    public async Task<UserSaveResult> ToggleActiveAsync(int id)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user == null) return Refuse("The account was not found.");
        if (user.IsActive && await adminAccounts.WouldLeaveNoActiveAdminAsync(user.Id, willBeActive: false,
            willBeAdmin: await users.IsInRoleAsync(user, SystemRoles.SystemAdmin))) return Refuse(LastAdminKey);
        user.IsActive = !user.IsActive;
        return await TogetherAsync(async () => Saved(await users.UpdateAsync(user)));
    }

    public async Task<UserResetResult> ResetAdminAsync(int id, int actorId, string? ip)
    {
        var result = await adminAccounts.ResetAdminAsync(actorId, id, ip);
        if (!result.Succeeded || string.IsNullOrEmpty(result.TemporaryPassword))
            return new UserResetResult(false, result.Status switch
            {
                AdminResetStatus.SelfResetNotAllowed => "You cannot reset your own account this way. Ask another administrator.",
                AdminResetStatus.TargetNotFound => "The account was not found.",
                AdminResetStatus.TargetNotAdmin => "Only another administrator's account can be reset this way.",
                AdminResetStatus.ActorNotAdmin => "Only an active administrator can reset an administrator account.",
                AdminResetStatus.AuditFailed
                    => "The password was changed but recording or session revocation failed. No temporary password is shown; run the reset again.",
                _ => "The reset failed. Nothing was shown; try again."
            });
        return new UserResetResult(true, null, result.TemporaryPassword, "Administrator Account Reset", "Temporary password",
            "Copy or print this password now. It cannot be shown again; if it is lost, reset the account again.", "/p/users", "Back to users");
    }

    public async Task<UserSaveResult> CreateRoleAsync(string name, string? displayName, string? description)
    {
        if (!string.IsNullOrWhiteSpace(name) && await roles.RoleExistsAsync(name))
            return new UserSaveResult(false, "A role with this name already exists.", Field: "name");
        var result = await roles.CreateAsync(new ApplicationRole(name)
            { DisplayName = displayName, Description = description, ConcurrencyStamp = Guid.NewGuid().ToString() });
        return Saved(result, RoleNotSavedKey);
    }

    public async Task<UserSaveResult> DeleteRoleAsync(int id)
    {
        if (await roles.FindByIdAsync(id.ToString()) is not { } role) return Refuse("The role was not found.");
        if (role.IsSystemRole || SystemRoles.Names.Contains(role.Name!)) return Refuse("System roles cannot be deleted.");
        try { return Saved(await roles.DeleteAsync(role), RoleNotSavedKey); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return Refuse("This role is still used and cannot be deleted.");
        }
    }
}
