using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>The steps waiting for a user, of every flow (a part of the engine; the data source <c>flow-tasks</c> and the badges of the menu read it).</summary>

/// <param name="sources">where pending work comes from (the flows); their items join before the summary and the sort.</param>
public class MyWorkService(IEnumerable<IMyWorkSource> sources) : IMyWorkService
{
    private async Task<List<MyApprovalItemDto>> AllAsync(int employeeId, IReadOnlyList<string> roles)
    {
        var all = new List<MyApprovalItemDto>();
        foreach (var source in sources) all.AddRange(await source.PendingAsync(employeeId, roles, CancellationToken.None));
        return all;
    }

    private static MyApprovalsSummaryDto Summarize(IReadOnlyCollection<MyApprovalItemDto> items) => new()
    {
        Total = items.Count,
        Overdue = items.Count(x => x.IsOverdue),
        Personal = items.Count(x => x.IsPersonal),
        WithSla = items.Count(x => x.DueDate.HasValue),
        ByModule = items.GroupBy(x => x.Module).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count())
    };

    public async Task<MyApprovalsSummaryDto> GetSummaryAsync(int employeeId, IReadOnlyList<string> roles) => Summarize(await AllAsync(employeeId, roles));

    /// <summary>Every step waiting for the user: overdue first, a personal one before the queue of a role, then by due date and age.</summary>
    public async Task<IReadOnlyList<MyApprovalItemDto>> OpenAsync(int employeeId, IReadOnlyList<string> roles)
        => (await AllAsync(employeeId, roles))
            .OrderByDescending(x => x.IsOverdue).ThenByDescending(x => x.IsPersonal).ThenBy(x => x.DueDate ?? DateTime.MaxValue)
            .ThenBy(x => x.AssignedDate).ThenBy(x => x.WorkflowInstanceStageId).ToList();
}
