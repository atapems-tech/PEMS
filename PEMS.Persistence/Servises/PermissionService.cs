using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>The permission matrix. The matrix rows are only its input: <see cref="Seed.AccessControlSeeder"/> copies them to the grants, and what a role may
/// do, a flag of the matrix or a named action, is one question to <see cref="IAccessControlService"/>.</summary>
public class PermissionService(PEMSDbContext context, IAccessControlService access) : IPermissionService, IRoleModuleActionService
{
    public async Task<List<RolePermissionDto>> GetMatrixAsync()
    {
        return await context.RolePermissions
            .OrderBy(x => x.RoleName).ThenBy(x => x.ModuleName)
            .Select(x => new RolePermissionDto
            {
                RolePermissionId = x.RolePermissionId,
                RoleName = x.RoleName,
                ModuleName = x.ModuleName,
                CanView = x.CanView,
                CanCreate = x.CanCreate,
                CanEdit = x.CanEdit,
                CanDelete = x.CanDelete,
                CanApprove = x.CanApprove,
                CanManualNumber = x.CanManualNumber,
                CanFreeze = x.CanFreeze,
                CanUnfreeze = x.CanUnfreeze,
                CanHold = x.CanHold,
                CanReleaseHold = x.CanReleaseHold
            })
            .ToListAsync();
    }

    public async Task SetPermissionsAsync(string roleName, IEnumerable<ModulePermissionInput> permissions)
    {
        var inputs = permissions.ToList();
        var moduleNames = inputs.Select(p => p.ModuleName).ToList();

        var existingByModule = await context.RolePermissions
            .Where(x => x.RoleName == roleName && moduleNames.Contains(x.ModuleName))
            .ToDictionaryAsync(x => x.ModuleName);

        foreach (var input in inputs)
        {
            if (!existingByModule.TryGetValue(input.ModuleName, out var existing))
            {
                existing = new RolePermission { RoleName = roleName, ModuleName = input.ModuleName };
                context.RolePermissions.Add(existing);
            }

            existing.CanView = input.CanView;
            existing.CanCreate = input.CanCreate;
            existing.CanEdit = input.CanEdit;
            existing.CanDelete = input.CanDelete;
            existing.CanApprove = input.CanApprove;
            existing.CanManualNumber = input.CanManualNumber;
            existing.CanFreeze = input.CanFreeze;
            existing.CanUnfreeze = input.CanUnfreeze;
            existing.CanHold = input.CanHold;
            existing.CanReleaseHold = input.CanReleaseHold;
        }

        await context.SaveChangesAsync();

        await Seed.AccessControlSeeder.SyncRoleFromRolePermissionsAsync(context, roleName);
    }

    public async Task<bool> HasPermissionAsync(IEnumerable<string> userRoles, string moduleName, string action)
        => (await access.AuthorizeForRolesAsync(userRoles, moduleName, action)).Allowed;

    public Task<bool> HasActionAsync(IEnumerable<string> userRoles, string module, string action) => HasPermissionAsync(userRoles, module, action);
}
