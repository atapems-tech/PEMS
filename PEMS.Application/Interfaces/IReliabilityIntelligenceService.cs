using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1090: what the executive indicators still read of the reliability figures; the pages read them from the sources of the model reliability.failure-record. It goes with the indicators.
/// </summary>
public interface IReliabilityIntelligenceService
{
    Task<List<RepeatFailureGroupDto>> GetRepeatFailuresAsync(DateTime? from, DateTime? to, int windowDays = 90);

    /// <summary>Per criticality class: the active equipment, and how many of it an active strategy covers (its own, or by an active assignment).</summary>
    Task<List<CriticalityFailureMaintenanceRowDto>> GetCriticalityFailureMaintenanceMatrixAsync();
}
