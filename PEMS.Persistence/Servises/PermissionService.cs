using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Services;

public class PermissionService : IPermissionService
{
    private readonly PEMSDbContext _context;
    private readonly IAccessControlService _accessControlService;

    public PermissionService(PEMSDbContext context, IAccessControlService accessControlService)
    {
        _context = context;
        _accessControlService = accessControlService;
    }

    public async Task<List<RolePermissionDto>> GetMatrixAsync()
    {
        return await _context.RolePermissions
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

        var existingByModule = await _context.RolePermissions
            .Where(x => x.RoleName == roleName && moduleNames.Contains(x.ModuleName))
            .ToDictionaryAsync(x => x.ModuleName);

        foreach (var input in inputs)
        {
            if (!existingByModule.TryGetValue(input.ModuleName, out var existing))
            {
                existing = new RolePermission { RoleName = roleName, ModuleName = input.ModuleName, CreatedDate = DateTime.Now };
                _context.RolePermissions.Add(existing);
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

        await _context.SaveChangesAsync();

        // طبق «PEMS Authorization Architecture Completion» فاز ۴ بند ۱۳: بدون این، تغییر Checkbox
        // این‌جا فقط RolePermission (ورودی Legacy) را به‌روزرسانی می‌کرد و تا Restart بعدی برنامه
        // به RolePermissionGrant (منبعی که AccessControlService واقعاً می‌خواند) نمی‌رسید.
        await PEMS.Persistence.Seed.AccessControlSeeder.SyncRoleFromRolePermissionsAsync(_context, roleName);
    }

    public async Task<bool> HasPermissionAsync(IEnumerable<string> userRoles, string moduleName, string action)
    {
        // طبق سند RBAC-ABAC Authorization Architecture (فاز ۱): تصمیم واقعی اکنون از
        // AccessControlService (که از RolePermissionGrant/Permission - Seed‌شده از همین
        // RolePermission - می‌خواند) می‌آید، نه مستقیم از RolePermissions این‌جا. رفتار باید
        // عیناً یکسان بماند - اثبات‌شده با AccessControlParityTests. GetMatrixAsync/
        // SetPermissionsAsync دست‌نخورده روی RolePermissions کار می‌کنند؛
        // AccessControlSeeder آن‌ها را به RolePermissionGrant همگام نگه می‌دارد.
        var decision = await _accessControlService.AuthorizeForRolesAsync(userRoles, moduleName, action);
        return decision.Allowed;
    }
}
