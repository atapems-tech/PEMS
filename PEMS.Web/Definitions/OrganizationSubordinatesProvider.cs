using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Organization;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1082: the people below the signed-in user on the organization chart as rows, in the order of the chart: <c>{ "kind": "grid", "provider": "organization-subordinates" }</c>.
/// Columns: <c>id</c> (the employee), <c>name</c>, <c>position</c>, <c>depth</c> (1: reports to the user directly). A user without an employee or without subordinates gets no row. It has no
/// parameters and answers only about the user who asks; what a page shows of these people comes from other sources, each with its own rights.
/// </summary>
public sealed class OrganizationSubordinatesProvider(IServiceScopeFactory scopes) : IGridDataProvider
{
    public const string ProviderKey = "organization-subordinates";
    public string Key => ProviderKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => (parameters ?? []).Select(p => new DefinitionFieldError("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a parameter of {ProviderKey}: it has none.")).ToList();

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (request.UserName is not { } userName) return ([], 0);
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (await db.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct) is not { } employee) return ([], 0);
        var below = await scope.ServiceProvider.GetRequiredService<IOrganizationSubordinateResolver>().GetSubordinatesAsync(employee, ct: ct);
        var rows = below.Select(s => (object)new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = s.EmployeeId, ["name"] = s.Name, ["position"] = s.PositionTitle, ["depth"] = s.Depth }).ToList();
        return (rows.Skip((request.Grid.Page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }
}
