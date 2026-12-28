using PEMS.Application.Interfaces;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// پیاده‌سازی ساده‌ی IPermissionService برای تست کنترلرهایی که HasPermissionAsync دارند -
/// عمداً موتور واقعی AccessControlService/RolePermissionGrant را دور می‌زند (که جای خودش
/// تست شده) و فقط رفتار Controller در برابر Allow/Deny را می‌سنجد. پیش‌فرض Allow=true.
/// </summary>
public class FakePermissionService : IPermissionService
{
    public bool AllowAll { get; set; } = true;
    public HashSet<(string Module, string Action)> Denied { get; } = new();

    /// <summary>SCRUM-546: (role, module, action) refused when every role of the check is listed (a check for one role is refused).</summary>
    public HashSet<(string Role, string Module, string Action)> DeniedForRole { get; } = new();

    /// <summary>(role, module, action) held although <see cref="AllowAll"/> is off.</summary>
    public HashSet<(string Role, string Module, string Action)> Granted { get; } = new();

    public Task<bool> HasPermissionAsync(IEnumerable<string> userRoles, string moduleName, string action)
    {
        if (Denied.Contains((moduleName, action))) return Task.FromResult(false);
        var roles = userRoles.ToList();
        if (roles.Count > 0 && roles.All(r => DeniedForRole.Contains((r, moduleName, action)))) return Task.FromResult(false);
        return Task.FromResult(AllowAll || roles.Any(r => Granted.Contains((r, moduleName, action))));
    }

    public Task<IReadOnlyList<string>> HeldAsync(string roleName, IReadOnlyCollection<string> rights) => Task.FromResult<IReadOnlyList<string>>([]);

    public Task<bool> SetAsync(string roleName, IReadOnlyCollection<string> rights, IReadOnlySet<string> held) => Task.FromResult(true);
}
