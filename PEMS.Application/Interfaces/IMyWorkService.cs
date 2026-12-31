using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>One list of what waits for my action, over the inbox of the workflow engine; it has no task table of its own.</summary>
public interface IMyWorkService
{
    Task<MyApprovalsSummaryDto> GetSummaryAsync(int employeeId, IReadOnlyList<string> roles);

    Task<IReadOnlyList<MyApprovalItemDto>> OpenAsync(int employeeId, IReadOnlyList<string> roles);
}
