namespace PEMS.Application.Interfaces;

/// <summary>SCRUM-1111: the two maintenance group writes of the maintenance master data; teams, positions and assignments are the organization models.</summary>
public interface IOrganizationStructureService
{
    Task<int> CreateGroupAsync(string code, string name, int disciplineId, int? parentMaintenanceGroupId, string? description);

    /// <summary>A null parent makes the group a root; a group is never its own parent nor under one of its own children.</summary>
    Task MoveGroupAsync(int maintenanceGroupId, int? newParentMaintenanceGroupId);
}
