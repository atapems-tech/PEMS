using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// طبق CMMS Production Baseline v1 بند ۲۵: هر عملیات دامنه‌ی اصلی باید یک Application Service
/// داشته باشد. Controller فقط باید نازک باشد.
/// </summary>
public interface IJobPlanService
{
    Task<PagedResult<JobPlanListDto>> GetListAsync(int page = 1, int pageSize = 50);

    Task<List<(int JobPlanId, string JobPlanNumber, string Title)>> GetPickerListAsync();

    Task<JobPlanDetailDto?> GetDetailsAsync(int jobPlanId);

    /// <summary>SCRUM-818: the saved values of one job plan for its edit form (one row, or none); the form definition names it as its load operation.</summary>
    [PEMS.Application.Common.PemsOperation("JobPlan", "One", "JobPlan.Edit")]
    Task<List<JobPlanFormRowDto>> GetFormRowAsync(int jobPlanId);

    [PEMS.Application.Common.PemsOperation("JobPlan", "Create", "JobPlan.Create")]

    Task<(bool Success, string? Error, int? Id)> CreateAsync(
        string title, string? scope, decimal? estimatedDurationHours, string? safetyRequirements, string? currentUserName,
        int? equipmentClassId = null, bool permitRequired = false, bool lotoRequired = false);

    [PEMS.Application.Common.PemsOperation("JobPlan", "Update", "JobPlan.Edit")]

    Task<(bool Success, string? Error)> UpdateAsync(
        int jobPlanId, string title, string? scope, decimal? estimatedDurationHours, string? safetyRequirements, string? currentUserName,
        int? equipmentClassId = null, bool permitRequired = false, bool lotoRequired = false);
}
