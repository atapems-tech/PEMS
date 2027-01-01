using PEMS.Application.DTOs;
using PEMS.Domain.Entities;

namespace PEMS.Application.Interfaces;

/// <summary>The sidebar, built from data.</summary>
public interface INavigationMenuService
{
    Task<IReadOnlyList<NavigationMenuItemDto>> GetMenuAsync(CancellationToken ct = default);

    Task<IReadOnlyList<NavigationMenuItemDto>> GetAllForAdminAsync(CancellationToken ct = default);

    Task<int> SyncDefaultsAsync(IReadOnlyList<NavigationMenuItemDefinition> definitions, CancellationToken ct = default, bool whole = false,
        IReadOnlyList<NavigationMenuItemDefinition>? before = null);

    Task<NavigationMenuResult> UpdateAsync(NavigationMenuItemEditInput input, CancellationToken ct = default);

    Task<NavigationMenuResult> MoveAsync(string key, bool up, CancellationToken ct = default);

    /// <param name="permissionExists">Whether "Resource.Action" is in the permission catalogue.</param>
    /// <param name="routeExists">Whether the program has this Area/Controller/Action (the Web layer knows).</param>
    Task<NavigationMenuResult> AddCustomLinkAsync(NavigationMenuCustomLinkInput input,
        Func<string, Task<bool>> permissionExists, Func<string?, string, string, bool> routeExists, CancellationToken ct = default);

    Task<NavigationMenuResult> DeleteCustomAsync(string key, CancellationToken ct = default);

    Task<IReadOnlyList<string>> GetViewPermissionNamesAsync(CancellationToken ct = default);
}
