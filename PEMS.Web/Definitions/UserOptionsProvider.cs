using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The options of a <c>user</c> field (SCRUM-1006): <c>{ "kind": "provider", "provider": "user-options", "parameters": { "activeOnly": true } }</c>. The value is the user name a user field stores,
/// the label the user's full name (the user name when it is empty). SCRUM-1080: <c>"value": "id"</c> gives the user id (for a field that stores one), <c>"exceptSelf": true</c> leaves the signed-in user out,
/// <c>"withEmployee": true</c> keeps only the users with an active employee; inactive users are left out unless <c>activeOnly</c> is false. Any signed-in user may read it, as an assignment picker needs.
/// </summary>
public sealed class UserOptionsProvider(IServiceScopeFactory scopes) : DefinitionHandler("user-options"), IDataSourceProvider
{
    public const int MaxOptions = 2000;

    protected override void Check(System.Text.Json.Nodes.JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        foreach (var flag in new[] { "activeOnly", "exceptSelf", "withEmployee", "byRelation" })
            if (parameters?[flag] is { } a && !(a is System.Text.Json.Nodes.JsonValue av && av.TryGetValue<bool>(out _)))
                errors.WrongType("/" + flag, flag + " is true or false.");
        if (parameters?["firstWithPermission"] is { } right && !(Str(right) is { } name && name.Split('.') is [{ Length: > 0 }, { Length: > 0 }]))
            errors.WrongType("/firstWithPermission", "firstWithPermission is a permission name, as in Module.Action.");
        if (parameters?["readers"] is { } readers && (EntityJson.Names(readers).Count == 0 || EntityJson.Names(readers).Any(string.IsNullOrWhiteSpace)))
            errors.WrongType("/readers", "readers is a list of role names: any other user gets no options.");
        if (parameters?["value"] is { } value && Str(value) is not ("id" or "userName"))
            errors.WrongType("/value", "value is userName (the default, what a user field stores) or id (what a field with a user id stores).");
    }

    /// <summary>SCRUM-1080: the place of an employee in <c>byRelation</c>: 0 a manager of the reader, 1 a peer, 2 somebody below, 3 anybody else. Pure.</summary>
    public static int RelationRank(PEMS.Application.Organization.OrgRelations relations, int? employee)
        => employee is not { } id ? 3 : relations.ManagerEmployeeIds.Contains(id) ? 0 : relations.PeerEmployeeIds.Contains(id) ? 1 : relations.SubordinateIds.Contains(id) ? 2 : 3;

    /// <summary>SCRUM-1080: whether these roles are given options: every user without <c>readers</c>, else a user with one of its roles. Pure.</summary>
    public static bool MayRead(string? readers, IReadOnlyCollection<string> roles)
        => string.IsNullOrWhiteSpace(readers) || EntityJson.Names(System.Text.Json.Nodes.JsonNode.Parse(readers)).Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        if (!MayRead(request.Parameters.GetValueOrDefault("readers"), request.Roles)) return [];
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var users = db.Users.AsNoTracking();
        if (request.Parameters.GetValueOrDefault("activeOnly") is not "false") users = users.Where(u => u.IsActive);
        // SCRUM-1080: the users whose role holds the right come first; withEmployee does not leave them out
        var right = request.Parameters.GetValueOrDefault("firstWithPermission");
        var holders = string.IsNullOrWhiteSpace(right) ? null : db.UserRoles.Where(ur => db.RolePermissionGrants.Any(g => g.IsActive && g.RoleId == ur.RoleId && db.Permissions.Any(p => p.PermissionId == g.PermissionId && p.IsActive && p.Name == right))).Select(ur => ur.UserId);
        if (request.Parameters.GetValueOrDefault("withEmployee") is "true")   // SCRUM-1080
            users = holders is null ? users.Where(u => db.Employees.Any(e => e.EmployeeId == u.EmployeeId && e.IsActive))
                : users.Where(u => holders.Contains(u.Id) || db.Employees.Any(e => e.EmployeeId == u.EmployeeId && e.IsActive));
        if (request.Parameters.GetValueOrDefault("exceptSelf") is "true") users = users.Where(u => u.UserName != request.UserName);
        var byId = request.Parameters.GetValueOrDefault("value") is "id";
        var ordered = holders is null ? users.OrderBy(u => u.FullName) : users.OrderBy(u => holders.Contains(u.Id) ? 0 : 1).ThenBy(u => u.FullName);
        var rows = await ordered.ThenBy(u => u.UserName).Take(MaxOptions).Select(u => new { u.Id, u.UserName, u.FullName, u.EmployeeId }).ToListAsync(ct);
        // SCRUM-1080: the reader's managers first, then the peers, the people below, the others; each by name
        if (request.Parameters.GetValueOrDefault("byRelation") is "true"
            && await db.Users.AsNoTracking().Where(u => u.UserName == request.UserName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct) is { } own)
        {
            var relations = await scope.ServiceProvider.GetRequiredService<PEMS.Application.Organization.IOrganizationSubordinateResolver>().GetRelationsAsync(own, null, ct);
            rows = rows.OrderBy(r => RelationRank(relations, r.EmployeeId)).ToList();   // a stable sort: the order by name stays inside each group
        }
        return rows.Where(r => !string.IsNullOrEmpty(r.UserName))
            .Select(r => new FieldOption { Value = byId ? r.Id.ToString(CultureInfo.InvariantCulture) : r.UserName!, Label = TranslatableText.Literal(string.IsNullOrWhiteSpace(r.FullName) ? r.UserName! : r.FullName) }).ToList();
    }
}
