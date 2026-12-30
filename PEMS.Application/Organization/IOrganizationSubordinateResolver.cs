namespace PEMS.Application.Organization;

public sealed record SubordinateInfo(int EmployeeId, string Name, string? PositionTitle, int Depth);

/// <summary>The relations of an employee in the organization chart: superiors (nearest first), subordinates (direct and indirect) and peers.</summary>
public sealed record OrgRelations(IReadOnlyList<int> ManagerEmployeeIds, IReadOnlyList<SubordinateInfo> Subordinates, IReadOnlyList<int> PeerEmployeeIds)
{
    public static OrgRelations Empty { get; } = new(Array.Empty<int>(), Array.Empty<SubordinateInfo>(), Array.Empty<int>());
    public IReadOnlySet<int> SubordinateIds => Subordinates.Select(s => s.EmployeeId).ToHashSet();
}

/// <summary>The position tree (Position.ParentPositionId) read downwards: the subordinates of an employee.</summary>
public interface IOrganizationSubordinateResolver
{
    Task<IReadOnlyList<SubordinateInfo>> GetSubordinatesAsync(int employeeId, bool includeIndirect = true, DateTime? asOf = null,
        CancellationToken ct = default);

    Task<OrgRelations> GetRelationsAsync(int employeeId, DateTime? asOf = null, CancellationToken ct = default);
}
