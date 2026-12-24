using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;

namespace PEMS.Persistence.Services;

/// <summary>
/// طبق CMMS-10a ADR-02: RolePermission موجود فقط View/Create/Edit/Delete/Approve را پوشش
/// می‌دهد و برای Permit (با ~۱۴ عمل عملیاتی مثل Issue/Suspend/Resume/Revoke) کافی نیست.
/// این سرویس یک مکانیزم Role/Module/Action عمومی و موازی است - RolePermission برای ۱۲ ماژول
/// موجود دست‌نخورده می‌ماند؛ ردیف‌های پیش‌فرض در permission-set هر ماژول است (actions، SCRUM-1348).
/// </summary>
public class RoleModuleActionService : IRoleModuleActionService
{
    private readonly PEMSDbContext _context;
    private readonly PEMS.Application.Interfaces.IAccessControlService _accessControlService;

    public RoleModuleActionService(PEMSDbContext context, PEMS.Application.Interfaces.IAccessControlService accessControlService)
    {
        _context = context;
        _accessControlService = accessControlService;
    }

    public async Task<bool> HasActionAsync(IEnumerable<string> userRoles, string module, string action)
    {
        // طبق سند RBAC-ABAC Authorization Architecture (فاز ۱): تصمیم واقعی اکنون از
        // AccessControlService می‌آید (که خودش عیناً همین استثنای Break-Glass زیر را دوباره
        // اعمال می‌کند - طبق سند PEMS-SEC-PERMIT-AUTH-001 بند ۱۲). رفتار باید یکسان بماند -
        // اثبات‌شده با AccessControlParityTests.
        var decision = await _accessControlService.AuthorizeForRolesAsync(userRoles, module, action);
        return decision.Allowed;
    }
}
