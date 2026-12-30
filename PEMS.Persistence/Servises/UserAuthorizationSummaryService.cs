using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>What the roles of a user allow, and which conflicts of duties they hold: the active SoD policies compared with those permissions, not a second
/// engine for duties.</summary>
public class UserAuthorizationSummaryService : IUserAuthorizationSummaryService
{
    private readonly PEMSDbContext _context;
    private readonly IAccessControlService _accessControlService;

    public UserAuthorizationSummaryService(PEMSDbContext context, IAccessControlService accessControlService)
    {
        _context = context;
        _accessControlService = accessControlService;
    }

    public async Task<List<EffectivePermissionDto>> GetEffectivePermissionsForRolesAsync(IEnumerable<string> roles)
    {
        var roleList = roles.ToArray();

        var permissions = await _context.Permissions
            .Where(p => p.IsActive)
            .OrderBy(p => p.ResourceName).ThenBy(p => p.ActionName)
            .ToListAsync();

        var decisions = await _accessControlService.AuthorizeForRolesAsync(roleList, permissions);
        return permissions.Zip(decisions, (p, decision) => new EffectivePermissionDto
        {
            ResourceName = p.ResourceName,
            ActionName = p.ActionName,
            Allowed = decision.Allowed,
            IsDestructive = p.IsDestructive,
            Detail = decision.Detail
        }).ToList();
    }

    public async Task<List<SoDExposureDto>> GetSoDExposureForRolesAsync(IEnumerable<string> roles)
    {
        var roleList = roles.ToArray();

        var activePolicies = await _context.SoDPolicies
            .Include(p => p.PermissionA)
            .Include(p => p.PermissionB)
            .Where(p => p.IsActive && p.PermissionA != null && p.PermissionB != null)
            .ToListAsync();

        if (activePolicies.Count == 0 || roleList.Length == 0)
            return new List<SoDExposureDto>();

        // only the two sides of the active policies are checked, not the whole catalogue
        var sides = activePolicies.SelectMany(p => new[] { p.PermissionA!, p.PermissionB! }).DistinctBy(p => p.PermissionId).ToList();
        var held = sides.Zip(await _accessControlService.AuthorizeForRolesAsync(roleList, sides)).Where(x => x.Second.Allowed)
            .Select(x => x.First.PermissionId).ToHashSet();

        return activePolicies.Select(policy => new SoDExposureDto
        {
            PermissionAName = policy.PermissionA!.Name,
            PermissionBName = policy.PermissionB!.Name,
            PolicyDescription = policy.Description,
            UserHoldsBoth = held.Contains(policy.PermissionAId) && held.Contains(policy.PermissionBId)
        }).ToList();
    }
}
