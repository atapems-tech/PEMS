namespace PEMS.Application.Interfaces;

/// <summary>
/// The findings of equipment condition (SCRUM-699) as an operation: raising one work request from a finding through the real work request service (the priority comes from the configured condition
/// to priority mapping, default Medium; the finding is linked and the work request records its source). Since SCRUM-1083 (Robust DEC) the list (entity grid with the equipment, mode and cause labels
/// and the computed source), the mode and cause choices and closing a finding run on the generic entity providers and <c>entity.update</c>, and recording a finding from a condition reading or an
/// inspection on <c>entity.create</c> with copyFrom steps (the condition is copied from the frozen evaluation of the reading, never recomputed).
/// </summary>
public interface IFindingOperations
{
    [PEMS.Application.Common.PemsOperation("Finding", "RaiseWorkRequest", "WorkRequest.Create")]
    Task<(bool Success, string? Error)> RaiseWorkRequestAsync(int? employeeId, int findingId);
}
