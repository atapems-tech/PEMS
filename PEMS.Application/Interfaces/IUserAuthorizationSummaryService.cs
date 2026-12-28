using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

public interface IUserAuthorizationSummaryService
{
    Task<List<EffectivePermissionDto>> GetEffectivePermissionsForRolesAsync(IEnumerable<string> roles);

    Task<List<SoDExposureDto>> GetSoDExposureForRolesAsync(IEnumerable<string> roles);
}
