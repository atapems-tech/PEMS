using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// SCRUM-1303 (redesign C3): a source of "my pending work", such as the tasks of model flows. <see cref="IMyWorkService"/> merges the items of every
/// source before its own filters, summary, sort and paging. Each item's <see cref="MyApprovalItemDto.WorkflowInstanceStageId"/> names the item among those of every source (a model task uses minus its id).
/// </summary>
public interface IMyWorkSource
{
    Task<IReadOnlyList<MyApprovalItemDto>> PendingAsync(int employeeId, IReadOnlyList<string> roles, CancellationToken ct);
}
