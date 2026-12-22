using System.Globalization;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;

namespace PEMS.Web.Functions.Workspace;

/// <summary>One waiting approval of the My Work page (SCRUM-730): the labels are in the language of the user, <c>RecordPath</c> is the page of the record ("" when it has none).</summary>
public sealed record MyWorkRow(int WorkflowInstanceStageId, string Module, string ModuleLabel, string Stage, bool IsPersonal, int RecordId, string RecordPath, DateTime AssignedDate, DateTime? DueDate, bool IsOverdue);

/// <summary>SCRUM-944: the counters of the My Work page as the baseline showed them: all, personal and overdue approvals (<c>WithSla</c> 0 means no stage has a deadline, so "overdue" means nothing),
/// unread notifications and open action items of the signed-in user.</summary>
public sealed record MyWorkSummaryRow(int Id, int Total, int Personal, int Overdue, int WithSla, int UnreadNotifications);

/// <summary>
/// SCRUM-1341 (W5-S): in the named-function home of the module workspace: the operations of the area MyWork, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-730: the My Work approvals as rows: the same service, the same order (overdue first, then personal), the same record links as the former page, labels in the language of the user.
/// Contract: The approvals waiting for the signed-in user as rows of a grid; the identity comes from the context (employee and roles of the request), never from an argument of the page.
/// </summary>
public sealed class MyWorkFunctions(IMyWorkService myWork, INotificationService notifications, IStringLocalizer<SharedResource> localizer, PEMS.Application.Definitions.IDefinitionStore? definitions = null)
{
    public const int PageSize = 100;
    public const int MaxPages = 50;

    [PEMS.Application.Common.PemsOperation("MyWork", "Approvals")]
    public async Task<List<MyWorkRow>> ApprovalsAsync(int? employeeId = null, IReadOnlyList<string>? roles = null, string? culture = null)
    {
        var fa = string.Equals(culture, "fa", StringComparison.OrdinalIgnoreCase);
        var rows = new List<MyWorkRow>();
        var targets = definitions is null ? null : await PEMS.Application.Definitions.ModuleSettings.MapAsync(definitions, PEMS.Application.Definitions.ModuleSettings.LinkTargets);   // SCRUM-1250 (wave 2g): the record pages the modules declare
        for (var page = 1; page <= MaxPages; page++)
        {
            var result = await myWork.GetApprovalsAsync(employeeId ?? 0, roles ?? [], null, false, false, page, PageSize);
            foreach (var t in result.Page.Items)
                rows.Add(new MyWorkRow(t.WorkflowInstanceStageId, t.Module, Module(t, fa, culture), Stage(t, fa, culture), t.IsPersonal, t.BusinessObjectId,
                    t.RecordPath ?? WorkflowTaskLinks.TryGetPath(t.BusinessObjectType, t.BusinessObjectId, targets) ?? "", t.AssignedDate, t.DueDate, t.IsOverdue));   // SCRUM-1250 (T3)
            if (result.Page.Items.Count == 0 || rows.Count >= result.Page.TotalCount) break;
        }
        return rows;
    }

    /// <summary>SCRUM-944: the counters of the former page (MyWorkController.Index): the approval summary of the service, the unread notifications of the user (the open action items are a source of their own module).</summary>
    [PEMS.Application.Common.PemsOperation("MyWork", "Summary")]
    public async Task<MyWorkSummaryRow> SummaryAsync(int? employeeId = null, int? userId = null, IReadOnlyList<string>? roles = null)
    {
        var summary = await myWork.GetSummaryAsync(employeeId ?? 0, roles ?? []);
        var unread = userId is { } u ? await notifications.GetUnreadCountAsync(u) : 0;
        return new MyWorkSummaryRow(1, summary.Total, summary.Personal, summary.Overdue, summary.WithSla, unread);
    }

    /// <summary>SCRUM-1303 (C3): the module's own title when the source gives one (a model module has no resx key), else the resx label of the platform module.</summary>
    private string Module(MyApprovalItemDto t, bool fa, string? culture)
    {
        if (t.ModuleTitle is not null || t.ModuleTitleFa is not null) return (fa ? t.ModuleTitleFa ?? t.ModuleTitle : t.ModuleTitle ?? t.ModuleTitleFa)!;
        return Label("MyWork_Module_" + t.Module, t.Module, culture);
    }

    private string Stage(MyApprovalItemDto t, bool fa, string? culture)
    {
        if (!fa) return t.StageName;
        if (!string.IsNullOrWhiteSpace(t.StageNameFa)) return t.StageNameFa!;
        return Label(WorkflowStageLabels.ResourceKey(t.StageName), t.StageName, culture);
    }

    private string Label(string key, string fallback, string? culture)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            if (!string.IsNullOrWhiteSpace(culture)) CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var s = localizer[key];
            return s.ResourceNotFound ? fallback : s.Value;
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
