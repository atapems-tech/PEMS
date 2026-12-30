using PEMS.Application.DTOs;
using PEMS.Domain.Entities;

namespace PEMS.Application.Interfaces;

/// <summary>The central authorization decision: Authorize(user, resource, action, resourceId, context).</summary>
public interface IAccessControlService
{
    /// <summary>The full decision for a user: the roles come from AspNetUserRoles and the active, not expired role assignments, and one AuthorizationAuditLog
    /// row is written.</summary>
    Task<AccessDecision> AuthorizeAsync(AccessControlRequest request);

    /// <summary>A decision from a list of roles alone (no scope, duties, expiry or audit), for a caller that knows the roles but not the user.</summary>
    Task<AccessDecision> AuthorizeForRolesAsync(IEnumerable<string> roles, string resourceName, string actionName);

    /// <summary>The same decision on many permissions at once, in the order given.</summary>
    async Task<IReadOnlyList<AccessDecision>> AuthorizeForRolesAsync(IReadOnlyCollection<string> roles, IReadOnlyCollection<Permission> permissions)
    {
        var decisions = new List<AccessDecision>();
        foreach (var permission in permissions) decisions.Add(await AuthorizeForRolesAsync(roles, permission.ResourceName, permission.ActionName));
        return decisions;
    }

    /// <summary>Writes a refusal that came before AuthorizeAsync (refused by role alone, unknown identity) to the same AuthorizationAuditLog.</summary>
    Task RecordDenialAsync(int? userId, string resourceName, string actionName, string? resourceId, string? ipAddress,
        AccessDecisionReason reason, string detail) => Task.CompletedTask;
}
