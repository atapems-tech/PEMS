using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>نمای واحد «کارهای منتظر اقدام من» روی کارتابل موتور گردش‌کار (بدون موتور/جدول Task جدید).</summary>
public interface IMyWorkService
{
    Task<MyApprovalsSummaryDto> GetSummaryAsync(int employeeId, IReadOnlyList<string> roles);

    Task<IReadOnlyList<MyApprovalItemDto>> OpenAsync(int employeeId, IReadOnlyList<string> roles);
}
