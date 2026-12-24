using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

// SCRUM-1250 (ERP round 1): IMaintenancePlanCommandService is deleted (plan create is the steps action maintenance-plan-create of the model work.pm-plan); the two interfaces of the
// maintenance strategy module stay in this file.
public interface IStrategyCoverageService
{
    Task<StrategyCoverageDto> GetCoverageAsync(int topUncoveredCritical = 100);
}
