namespace PEMS.Application.Interfaces;

/// <summary>What a role may do: the question every part of the program asks, and the standard rights an administrator ticks on the permission matrix. A right
/// is named <c>Resource.Action</c>.</summary>
public interface IPermissionService
{
    Task<bool> HasPermissionAsync(IEnumerable<string> userRoles, string moduleName, string action);

    /// <summary>Those of <paramref name="rights"/> the role holds.</summary>
    Task<IReadOnlyList<string>> HeldAsync(string roleName, IReadOnlyCollection<string> rights);

    /// <summary>The role holds those of <paramref name="rights"/> that are in <paramref name="held"/> and no other of them.
    /// Its other rights stay. False: there is no such role.</summary>
    Task<bool> SetAsync(string roleName, IReadOnlyCollection<string> rights, IReadOnlySet<string> held);
}
