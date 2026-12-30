using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

public interface INavigationVisibilityOverrideService
{
    /// <summary>Every active override of these role names: the sidebar of a user knows the names of the roles (ICurrentUserService), not their ids.</summary>
    Task<List<NavigationVisibilityOverrideDto>> GetOverridesForRoleNamesAsync(IEnumerable<string> roleNames);

    Task SetOverrideAsync(int roleId, string moduleKey, bool isVisible, string actingUser);

    Task ClearOverrideAsync(int roleId, string moduleKey);
}
