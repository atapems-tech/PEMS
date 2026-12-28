using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>A source of "my pending work", such as the tasks of model flows.</summary>
public interface IMyWorkSource
{
    Task<IReadOnlyList<MyApprovalItemDto>> PendingAsync(int employeeId, IReadOnlyList<string> roles, CancellationToken ct);
}
