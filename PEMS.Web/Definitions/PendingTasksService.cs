using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.WorkflowPlatform.Dtos;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>The steps waiting for a user, of every flow (SCRUM-1087: a part of the engine; the data source <c>flow-tasks</c> and the badges of the menu read it).</summary>

public class MyWorkService : IMyWorkService
{
    private readonly IWorkflowRuntime _runtime;
    private readonly IReadOnlyList<IMyWorkSource> _sources;

    /// <param name="sources">SCRUM-1303 (C3): the other sources of pending work (model flows); their items join the platform's before the filters, summary, sort and paging.</param>
    public MyWorkService(IWorkflowRuntime runtime, IEnumerable<IMyWorkSource>? sources = null)
    {
        _runtime = runtime;
        _sources = sources?.ToList() ?? [];
    }

    private async Task<List<MyApprovalItemDto>> AllAsync(int employeeId, IReadOnlyList<string> roles)
    {
        var all = (await _runtime.GetPendingTasksAsync(employeeId, roles)).Select(Map).ToList();
        foreach (var source in _sources) all.AddRange(await source.PendingAsync(employeeId, roles, CancellationToken.None));
        return all;
    }

    private static MyApprovalItemDto Map(PendingTaskDto t) => new()
    {
        WorkflowInstanceId = t.WorkflowInstanceId,
        WorkflowInstanceStageId = t.WorkflowInstanceStageId,
        Module = t.Module,
        BusinessObjectType = t.BusinessObjectType,
        BusinessObjectId = t.BusinessObjectId,
        StageName = t.StageName,
        StageNameFa = t.StageNameFa,
        AssignedDate = t.AssignedDate,
        DueDate = t.DueDate,
        IsOverdue = t.IsOverdue,
        IsPersonal = t.IsPersonal
    };

    private static MyApprovalsSummaryDto Summarize(IReadOnlyCollection<MyApprovalItemDto> items) => new()
    {
        Total = items.Count,
        Overdue = items.Count(x => x.IsOverdue),
        Personal = items.Count(x => x.IsPersonal),
        WithSla = items.Count(x => x.DueDate.HasValue),
        ByModule = items.GroupBy(x => x.Module).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count())
    };

    public async Task<MyApprovalsSummaryDto> GetSummaryAsync(int employeeId, IReadOnlyList<string> roles)
    {
        return Summarize(await AllAsync(employeeId, roles));
    }

    public async Task<MyApprovalsPageDto> GetApprovalsAsync(int employeeId, IReadOnlyList<string> roles, string? module, bool overdueOnly, bool personalOnly, int page, int pageSize)
    {
        // مرجع واحد: همان منبعی که موتور هنگام اقدام اعمال می‌کند (نقش / کاندیدای Snapshot / تفکیک وظایف)
        var all = await AllAsync(employeeId, roles);
        var summary = Summarize(all);   // شمارنده‌ها همیشه کل کارتابل کاربر را نشان می‌دهند، نه فقط صفحه‌ی فیلترشده

        IEnumerable<MyApprovalItemDto> q = all;
        if (!string.IsNullOrWhiteSpace(module)) q = q.Where(x => string.Equals(x.Module, module, StringComparison.OrdinalIgnoreCase));
        if (overdueOnly) q = q.Where(x => x.IsOverdue);
        if (personalOnly) q = q.Where(x => x.IsPersonal);

        var ordered = q.OrderByDescending(x => x.IsOverdue)
            .ThenByDescending(x => x.IsPersonal)          // کار شخصی قبل از صف نقش (وگرنه زیر صدها کار صف گم می‌شود)
            .ThenBy(x => x.DueDate ?? DateTime.MaxValue)
            .ThenBy(x => x.AssignedDate)
            .ThenBy(x => x.WorkflowInstanceStageId)
            .ToList();

        page = page < 1 ? 1 : page;
        pageSize = DataGridPageSize.Normalize(pageSize);
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new MyApprovalsPageDto
        {
            Page = new PagedResult<MyApprovalItemDto> { Items = items, Page = page, PageSize = pageSize, TotalCount = ordered.Count },
            Summary = summary,
            Module = string.IsNullOrWhiteSpace(module) ? null : module,
            OverdueOnly = overdueOnly,
            PersonalOnly = personalOnly
        };
    }
}
