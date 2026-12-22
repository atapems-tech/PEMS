using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// ساخت Maintenance Plan از یک «تخصیص» (نسخه‌ی استراتژی + تگ). تجهیز همیشه از تخصیص مشتق
/// می‌شود - هیچ equipmentId از کلاینت پذیرفته نمی‌شود.
/// </summary>
public interface IMaintenancePlanCommandService
{
    Task<PlanFormContextDto?> GetFormContextAsync(int assignmentId);

    Task<OpResult> CreateAsync(PlanInputDto input, StrategyActor actor, DateTime? now = null);

    Task<OpResult> DeactivateAsync(int maintenancePlanId, StrategyActor actor);
}

public interface IStrategyCoverageService
{
    Task<StrategyCoverageDto> GetCoverageAsync(int topUncoveredCritical = 100);
}
