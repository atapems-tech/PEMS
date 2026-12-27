using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Organization;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The people below the signed-in user on the organization chart as rows, in the order of the chart: <c>{ "kind": "grid", "provider":
/// "organization-subordinates" }</c>.</summary>
public sealed class OrganizationSubordinatesProvider(IServiceScopeFactory scopes) : DefinitionHandler(ProviderKey), IGridDataProvider
{
    public const string ProviderKey = "organization-subordinates";

    public override IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
        => NoParameters(parameters, $"{ProviderKey}: it has none");

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        if (request.UserName is not { } userName) return ([], 0);
        using var scope = ActionScope.Open(scopes);
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        if (await db.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct) is not { } employee)
            return ([], 0);
        var below = await scope.ServiceProvider.GetRequiredService<IOrganizationSubordinateResolver>().GetSubordinatesAsync(employee, ct: ct);
        var rows = below.Select(s => (object)new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = s.EmployeeId, ["name"] = s.Name,
            ["position"] = s.PositionTitle, ["depth"] = s.Depth }).ToList();
        return (rows.Skip((request.Grid.Page - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }
}
