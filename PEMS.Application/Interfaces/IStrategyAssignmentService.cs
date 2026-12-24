using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>SCRUM-1350: the identity of a tag (class, place, criticality) for the work order page; the assignment itself is the model maintenance.strategy-assignment.</summary>
public interface IStrategyAssignmentService
{
    Task<EquipmentIdentityDto?> GetEquipmentIdentityAsync(int equipmentId);
}
