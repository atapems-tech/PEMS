using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

public interface IVDRService
{
    // طبق سند Global Data Grid Standard فاز ۲: فهرست صفحه‌بندی‌شده‌ی سمت-SQL
    Task<PagedResult<VDRListItemDto>> GetPagedAsync(
        int? projectId, int? vendorId, string? workflowStatus, int page, int pageSize, string? search = null);

    /// <summary>
    /// SCRUM-409: همه‌ی ردیف‌های منطبق با همان فیلترهای فهرست (بدون صفحه‌بندی) برای خروجی Excel؛ حداکثر <paramref name="maxRows"/> ردیف
    /// برگردانده می‌شود و Total تعداد واقعی منطبق است تا فراخواننده سقف را تشخیص دهد.
    /// </summary>
    Task<(List<VDRListItemDto> Items, int Total)> GetAllMatchingAsync(
        int? projectId, int? vendorId, string? workflowStatus, string? search, int maxRows);

    Task<VDRItemDto?> GetByIdAsync(int id);

    Task<VDRDashboardDto> GetDashboardAsync(int? projectId = null);
}
