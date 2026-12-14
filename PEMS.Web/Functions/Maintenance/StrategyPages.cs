using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Common;
using PEMS.Persistence.Context;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;
using PEMS.Web.Security;
using System.Text;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Maintenance;

public sealed record StrategyCoverageSummaryRow(int Id, int TotalEquipment, int CoveredEquipment, double CoveredPercent, int UnratedEquipment, int UnclassifiedEquipment, int CriticalWithoutStrategyTotal, bool NoCriticalityData);
public sealed record StrategyCoverageGroupRow(string Key, int TotalEquipment, int WithApprovedStrategy, int WithoutStrategy, double CoveragePercent);
public sealed record StrategyUncoveredRow(int EquipmentId, string Tag, string Name, string? EquipmentClassName, string? Area, string? Unit, string? CriticalityClass);
public sealed record StrategyTagIdentityRow(int EquipmentId, string Tag, string Name, string? EquipmentClassName, string? AreaUnit, string? CriticalityClass);
public sealed record StrategyTagAssignmentRow(int AssignmentId, int MaintenanceStrategyId, int StrategyVersion, string OverrideStatus, int PlanCount);
public sealed record StrategyTagPlanRow(int MaintenancePlanId, string PlanNumber, string Title, int? StrategyVersion, DateTime? NextDueDate);
public sealed record StrategyTagWorkOrderRow(int WorkOrderId, string WorkOrderNumber, string Status, string Priority);
public sealed record StrategyListRow(int Id, string? EquipmentClass, string? EquipmentTag, string StrategyType, string FailureMode, string Consequence, string? Frequency, string Status, int Version, int AssignedTags, bool ReviewOverdue, string? Justification);
public sealed record StrategyHeadRow(int Id, string Title, string Status, string StatusCode, int Version, string? EquipmentClass, string StrategyType, string FailureMode, string Consequence, bool HiddenFailure, string? TaskType, string? OwnerDiscipline,
    string? Frequency, string? Source, string? FunctionalFailure, string? FailureEffect, string? Cbm, string? Thresholds, int? PfIntervalDays, int? InspectionIntervalDays, string? Justification, DateTime? ReviewDate, string? Approved, string? LegacyTag,
    bool CanEdit, bool CanSubmit, bool CanReview, bool CanActivate, bool CanRetire, bool CanAssign, bool SeparationNotice);
public sealed record StrategyVersionRow(int Id, int Version, string Status, DateTime? ApprovedAt, bool IsCurrent);
public sealed record StrategyAssignmentRow(int Id, int EquipmentId, string Tag, string EquipmentName, string? EquipmentClass, string Status, string Override, string? OverrideJustification, int PlanCount, DateTime AssignedDate, bool CanRequestOverride, bool CanDecideOverride, bool CanUnassign);
public sealed record StrategyPlanRow(int Id, string PlanNumber, string Tag, string Title, string Version, bool OutOfSync);
public sealed record StrategyHistoryRow(int Id, DateTime When, string? Who, string Action, string? FromStatus, string? ToStatus, string? Summary, string? Comment);
public sealed record StrategyFileAnswer(byte[] Bytes, string FileName, string ContentType);

/// <summary>
/// SCRUM-1319 (W1-M, G-NF): in the named-function home of the module maintenance: the strategy list, details, coverage and tag pages (same operations, permissions and texts).
/// Was: SCRUM-829: the coverage report, the tag view and the failure-mode picker of MaintenanceStrategyController as read operations over the same services (see <see cref="IStrategyPagesOperations"/>).
/// Contract: SCRUM-829: the read screens of MaintenanceStrategyController that are not the list, details or forms: the coverage report (figures, two breakdowns, the uncovered critical equipment and its CSV), the maintenance view of one tag and the failure-mode picker. MaintenanceStrategy.View is the right the controller checked on each of them.
/// </summary>
public sealed class StrategyPagesFunctions(IStrategyCoverageService coverage, IStrategyAssignmentService assignments, IFailureModeCatalogService catalog,
    IMaintenanceStrategyService strategies, ICurrentUserService currentUser, IPermissionService permissions, PEMSDbContext context, IStringLocalizer<SharedResource> localizer, IMemoryCache? cache = null)
{

    private Task<StrategyCoverageDto> GetCoverageCachedAsync()
        => cache is null
            ? coverage.GetCoverageAsync()
            : cache.GetOrCreateAsync("strategy:coverage:default", entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(10);
                return coverage.GetCoverageAsync();
            })!;

    private Task<TagMaintenanceViewDto?> GetTagViewCachedAsync(int equipmentId)
        => cache is null
            ? assignments.GetTagViewAsync(equipmentId)
            : cache.GetOrCreateAsync($"strategy:tag-view:{equipmentId}", entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5);
                return assignments.GetTagViewAsync(equipmentId);
            });

    [PemsOperation("StrategyPage", "CoverageSummary", "MaintenanceStrategy.View")]
    public async Task<List<StrategyCoverageSummaryRow>> CoverageSummaryAsync()
    {
        var c = await GetCoverageCachedAsync();
        var pct = c.TotalEquipment == 0 ? 0 : Math.Round(100.0 * c.CoveredEquipment / c.TotalEquipment, 1);
        return [new StrategyCoverageSummaryRow(1, c.TotalEquipment, c.CoveredEquipment, pct, c.UnratedEquipment, c.UnclassifiedEquipment, c.CriticalWithoutStrategyTotal, c.UnratedEquipment == c.TotalEquipment && c.TotalEquipment > 0)];
    }

    private static List<StrategyCoverageGroupRow> Groups(IEnumerable<CoverageRowDto> rows)
        => rows.Select(r => new StrategyCoverageGroupRow(r.Key, r.TotalEquipment, r.WithApprovedStrategy, r.WithoutStrategy, r.CoveragePercent)).ToList();

    [PemsOperation("StrategyPage", "CoverageByCriticality", "MaintenanceStrategy.View")]
    public async Task<List<StrategyCoverageGroupRow>> CoverageByCriticalityAsync() => Groups((await GetCoverageCachedAsync()).ByCriticality);

    [PemsOperation("StrategyPage", "CoverageByClass", "MaintenanceStrategy.View")]
    public async Task<List<StrategyCoverageGroupRow>> CoverageByClassAsync() => Groups((await GetCoverageCachedAsync()).ByClass);

    [PemsOperation("StrategyPage", "UncoveredCritical", "MaintenanceStrategy.View")]
    public async Task<List<StrategyUncoveredRow>> UncoveredCriticalAsync()
        => (await GetCoverageCachedAsync()).CriticalWithoutStrategy
            .Select(r => new StrategyUncoveredRow(r.Equipment.EquipmentId, r.Equipment.Tag, r.Equipment.Name, r.Equipment.EquipmentClassName, r.Equipment.Area, r.Equipment.Unit, r.Equipment.CriticalityClass)).ToList();

    [PemsOperation("StrategyPage", "UncoveredCsv", "MaintenanceStrategy.View")]
    public async Task<StrategyFileAnswer> UncoveredCsvAsync()
    {
        var all = await coverage.GetCoverageAsync(topUncoveredCritical: 5000);
        var sb = new StringBuilder("Tag,Name,Class,Area,Unit,Criticality\n");
        foreach (var r in all.CriticalWithoutStrategy)
        {
            var e = r.Equipment;
            sb.Append(string.Join(',', new[] { e.Tag, e.Name, e.EquipmentClassName, e.Area, e.Unit, e.CriticalityClass }.Select(v => "\"" + (v ?? "").Replace("\"", "\"\"") + "\""))).Append('\n');
        }
        return new StrategyFileAnswer(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "critical-equipment-without-strategy.csv", "text/csv");
    }

    [PemsOperation("StrategyPage", "TagIdentity", "MaintenanceStrategy.View")]
    public async Task<List<StrategyTagIdentityRow>> TagIdentityAsync(int equipmentId)
    {
        var v = await GetTagViewCachedAsync(equipmentId);
        if (v == null) return [];
        var e = v.Equipment;
        var areaUnit = string.Join(" / ", new[] { e.Area, e.Unit }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return [new StrategyTagIdentityRow(e.EquipmentId, e.Tag, e.Name, e.EquipmentClassName, areaUnit.Length > 0 ? areaUnit : null, e.CriticalityClass)];
    }

    [PemsOperation("StrategyPage", "TagAssignments", "MaintenanceStrategy.View")]
    public async Task<List<StrategyTagAssignmentRow>> TagAssignmentsAsync(int equipmentId)
        => (await GetTagViewCachedAsync(equipmentId))?.Assignments.Select(a => new StrategyTagAssignmentRow(a.AssignmentId, a.MaintenanceStrategyId, a.StrategyVersion, a.OverrideStatus, a.PlanCount)).ToList() ?? [];

    [PemsOperation("StrategyPage", "TagPlans", "MaintenanceStrategy.View")]
    public async Task<List<StrategyTagPlanRow>> TagPlansAsync(int equipmentId)
        => (await GetTagViewCachedAsync(equipmentId))?.Plans.Select(p => new StrategyTagPlanRow(p.MaintenancePlanId, p.PlanNumber, p.Title, p.StrategyVersion, p.NextDueDate)).ToList() ?? [];

    [PemsOperation("StrategyPage", "TagWorkOrders", "MaintenanceStrategy.View")]
    public async Task<List<StrategyTagWorkOrderRow>> TagWorkOrdersAsync(int equipmentId)
        => (await GetTagViewCachedAsync(equipmentId))?.OpenWorkOrders.Select(w => new StrategyTagWorkOrderRow(w.WorkOrderId, w.WorkOrderNumber, w.Status, w.Priority)).ToList() ?? [];

    /// <summary>The failure-mode picker (served as JSON at /x/strategy-failure-modes): the modes of a class with their causes.</summary>
    [PemsOperation("StrategyPage", "FailureModes", "MaintenanceStrategy.View")]
    public Task<List<FailureModeOptionDto>> FailureModesAsync(int? classId = null, string? q = null) => catalog.SearchAsync(classId, q, 50);

    private Task<bool> Can(string action) => permissions.HasPermissionAsync(currentUser.Roles, "MaintenanceStrategy", action);

    /// <summary>The list of strategies (served at /d/strategy-list); the filters of the old page are the columns of the list.</summary>
    [PemsOperation("StrategyPage", "List", "MaintenanceStrategy.View")]
    public async Task<List<StrategyListRow>> ListAsync()
    {
        // the old page hid replaced versions unless asked for; the status column filters the rest
        var result = await strategies.GetListAsync(new StrategyListFilter { Page = 1, PageSize = 5000 });
        return result.Items.Where(x => x.Status != RcmCodes.Status.Superseded).Select(s => new StrategyListRow(s.MaintenanceStrategyId, s.EquipmentClassName, s.EquipmentTagNumber,
            localizer.Label("StrategyType", s.StrategyType), FailureModeText(s), localizer.Label("Consequence", s.ConsequenceCategory), localizer.Label("Frequency", s.Frequency), localizer.Label("Status", s.Status),
            s.VersionNumber, s.AssignedTagCount, s.ReviewOverdue, s.Justification is { Length: > 140 } j ? j[..140] + "..." : s.Justification)).ToList();
    }

    private string FailureModeText(MaintenanceStrategyListDto s)
        => !string.IsNullOrEmpty(s.FailureModeName) ? RcmDisplay.Name(s.FailureModeName, s.FailureModeNameFa)
            : !string.IsNullOrEmpty(s.FailureModeCode) ? s.FailureModeCode + " (" + localizer["Rcm_NotInCatalog"].Value + ")"
            : localizer["Rcm_MissingFailureMode"].Value;

    [PemsOperation("StrategyPage", "Head", "MaintenanceStrategy.View")]
    public async Task<List<StrategyHeadRow>> HeadAsync(int id)
    {
        var d = await strategies.GetDetailAsync(id);
        if (d == null) return [];
        var i = d.Input;
        var actor = await context.ResolveStrategyActorAsync(currentUser);
        bool canEdit = await Can("Edit"), canApprove = await Can("Approve");
        var live = d.IsActive && d.Status != "Retired" && d.Status != "Superseded";
        var isAuthor = actor.EmployeeId.HasValue && d.AuthorEmployeeId == actor.EmployeeId;
        var cbm = i.StrategyType is "CBM" or "Predictive" ? (i.CbmParameter + " " + i.ThresholdUnit).Trim() : null;
        var thresholds = i.StrategyType is "CBM" or "Predictive" ? i.AlarmThreshold + " / " + i.TripThreshold : null;
        var approved = string.IsNullOrEmpty(d.ApprovedBy) ? null : (d.ApprovedBy + " " + (d.ApprovedAt?.ToString("yyyy-MM-dd") ?? "")).Trim();
        return [new StrategyHeadRow(d.MaintenanceStrategyId, string.IsNullOrWhiteSpace(i.Title) ? localizer["Rcm_Strategy"].Value : i.Title!, localizer.Label("Status", d.Status), d.Status, d.VersionNumber, d.EquipmentClassName,
            localizer.Label("StrategyType", i.StrategyType), RcmDisplay.Name(d.FailureModeName, d.FailureModeNameFa), localizer.Label("Consequence", i.ConsequenceCategory) + (i.IsHiddenFailure ? " / " + localizer["Rcm_HiddenFailure"].Value : ""), i.IsHiddenFailure,
            localizer.Label("TaskType", i.TaskType), d.OwnerDisciplineName, (localizer.Label("Frequency", i.Frequency) + (i.DefaultIntervalDays.HasValue ? $" ({i.DefaultIntervalDays} d)" : "")).Trim(), localizer.Label("Source", i.Source),
            i.FunctionalFailure, i.FailureEffect, cbm, thresholds, i.PfIntervalDays, i.InspectionIntervalDays, i.Justification, i.ReviewDate, approved, d.LegacyEquipmentTag,
            canEdit && live, canEdit && d.Status == "Draft", canApprove && d.Status == "InReview", canApprove && d.Status == "Approved", canApprove && live, canApprove && d.Status is "Approved" or "Active", isAuthor && canApprove && d.Status == "InReview")];
    }

    [PemsOperation("StrategyPage", "Versions", "MaintenanceStrategy.View")]
    public async Task<List<StrategyVersionRow>> VersionsAsync(int id)
    {
        var d = await strategies.GetDetailAsync(id);
        return d == null || d.Versions.Count < 2 ? [] : d.Versions.Select(v => new StrategyVersionRow(v.MaintenanceStrategyId, v.VersionNumber, localizer.Label("Status", v.Status), v.ApprovedAt, v.MaintenanceStrategyId == id)).ToList();
    }

    [PemsOperation("StrategyPage", "Assignments", "MaintenanceStrategy.View")]
    public async Task<List<StrategyAssignmentRow>> AssignmentsAsync(int id)
    {
        var d = await strategies.GetDetailAsync(id);
        if (d == null) return [];
        bool canEdit = await Can("Edit"), canApprove = await Can("Approve");
        var usable = d.Status is "Approved" or "Active";
        return d.Assignments.Select(a => new StrategyAssignmentRow(a.AssignmentId, a.Equipment.EquipmentId, a.Equipment.Tag, a.Equipment.Name, a.Equipment.EquipmentClassName, a.Status,
            a.OverrideStatus == "None" ? "" : localizer.Label("OverrideStatus", a.OverrideStatus) + (a.OverrideIntervalDays.HasValue ? " " + a.OverrideIntervalDays + " d" : ""), a.OverrideJustification, a.PlanCount, a.AssignedDate,
            a.OverrideStatus == "None" && canEdit && usable, a.OverrideStatus == "Pending" && canApprove, canApprove)).ToList();
    }

    [PemsOperation("StrategyPage", "Plans", "MaintenanceStrategy.View")]
    public async Task<List<StrategyPlanRow>> PlansAsync(int id)
        => (await strategies.GetDetailAsync(id))?.Plans.Select(p => new StrategyPlanRow(p.MaintenancePlanId, p.PlanNumber, p.Tag, p.Title, "v" + p.StrategyVersion, p.OutOfSync)).ToList() ?? [];

    [PemsOperation("StrategyPage", "History", "MaintenanceStrategy.View")]
    public async Task<List<StrategyHistoryRow>> HistoryAsync(int id)
        => (await strategies.GetDetailAsync(id))?.History.Select((h, n) => new StrategyHistoryRow(n + 1, h.Timestamp, h.ActorName, h.Action, h.FromStatus, h.ToStatus, h.ChangesSummary, h.Comment)).ToList() ?? [];
}
