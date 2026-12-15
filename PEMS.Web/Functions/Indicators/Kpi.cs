using System.Globalization;
using Microsoft.Extensions.Localization;
using PEMS.Application.Common;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Functions.Workspace;   // SCRUM-1341: ReportReads after the W5 close step moves it into the home
using PEMS.Web.Resources;
using PEMS.Web.Services;   // SCRUM-1341: ReportReads until the W5 close step

namespace PEMS.Web.Functions.Indicators;

/// <summary>One tile of the executive KPI dashboard as text (value, target, status). <c>SectionKey</c> is the stable section name and <c>Tone</c> the colour of the status
/// (success, warning, danger or empty), so a page can lay the tiles out per section and colour them in any language (SCRUM-944).</summary>
public sealed record KpiTileRow(string Section, string Kpi, string Value, string Target, string Status, string Detail, string SectionKey = "", string Tone = "");

/// <summary>One chip of the executive overview: how many KPIs have a status (met, near, missed, no data), with its label, tone, icon and icon colour as at the baseline (SCRUM-944).</summary>
public sealed record KpiOverviewRow(string StatusKey, string Status, int Count, string Tone, string Icon, string IconClass);

/// <summary>One KPI target (empty target = no target).</summary>
public sealed record KpiTargetRow(string Key, string Section, string Direction, string Unit, string Target, string Warn, string Source);

/// <summary>The answer of saving a target: the error is a resource key.</summary>
public sealed record KpiSaveResult(bool Success, string? ErrorKey);

/// <summary>
/// SCRUM-1341 (W5-S): in the named-function home of the module indicators: the operations of the area Kpi, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-713: what KpiController did, as operations: the same services (KPI, reliability, executive, targets), the same period clamp (at most 366 days, swapped dates normalised), the same number parsing for targets.
/// Contract: The KPI pages as operations (SCRUM-713): the classic dashboard, the executive dashboard with its targets, and the target save (permission Reliability.Edit).
/// </summary>
public sealed class KpiFunctions(IKpiService kpi, IReliabilityService reliability, IExecutiveKpiService executive, IKpiTargetService targets, IStringLocalizer<SharedResource> loc)
{
    private const int MaxPeriodDays = 366;

    private string T(string key) { var text = loc[key]; return text.ResourceNotFound ? key : text.Value; }
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [PEMS.Application.Common.PemsOperation("Kpi", "Dashboard", "Reliability.View")]
    public async Task<List<ReportRow>> DashboardAsync(DateTime? fromDate = null, DateTime? toDate = null)
    {
        var cost = await kpi.GetCostKpisAsync(fromDate, toDate);
        var maintenance = await kpi.GetMaintenanceKpisAsync(fromDate, toDate);
        var fleet = await reliability.GetFleetReliabilityAsync();
        var rows = new List<ReportRow>();
        rows.AddRange(ReportReads.Flatten(cost, Label).Select(r => r with { Section = T("Rpt_Cost") }));
        rows.AddRange(ReportReads.Flatten(maintenance, Label).Select(r => r with { Section = T("Rpt_Maintenance") }));
        var withAvailability = fleet.Where(x => x.AvailabilityPercent.HasValue).ToList();
        rows.Add(new(T("Rpt_Reliability"), T("Rpt_EquipmentWithFailures"), fleet.Count.ToString(Inv), "Summary", fleet.Count, Field: "EquipmentWithFailuresCount"));
        rows.Add(new(T("Rpt_Reliability"), T("Rpt_TotalFailureCount"), fleet.Sum(x => x.FailureCount).ToString(Inv), "Summary", fleet.Sum(x => x.FailureCount), Field: "TotalFailureCount"));
        rows.Add(new(T("Rpt_Reliability"), T("Rpt_AverageAvailabilityPercent"), withAvailability.Count > 0 ? withAvailability.Average(x => x.AvailabilityPercent!.Value).ToString("N1", Inv) : "", "Summary",
            withAvailability.Count > 0 ? withAvailability.Average(x => x.AvailabilityPercent!.Value) : null, Field: "AverageAvailabilityPercent"));
        // SCRUM-944: the two splits the baseline drew as donuts (cost by cost type, work mix), one row per slice under a stable key
        rows.Add(new(T("Rpt_Cost"), T("Labor Cost"), cost.LaborCost.ToString("N0", Inv), "CostSplit", (double)cost.LaborCost));
        rows.Add(new(T("Rpt_Cost"), T("Material Cost"), cost.MaterialCost.ToString("N0", Inv), "CostSplit", (double)cost.MaterialCost));
        rows.Add(new(T("Rpt_Cost"), T("Contractor Cost"), cost.ContractorCost.ToString("N0", Inv), "CostSplit", (double)cost.ContractorCost));
        rows.Add(new(T("Rpt_Maintenance"), T("Planned (Preventive)"), maintenance.PlannedPercent.ToString("N1", Inv), "WorkMix", maintenance.PlannedPercent));
        rows.Add(new(T("Rpt_Maintenance"), T("Unplanned (Corrective)"), maintenance.UnplannedPercent.ToString("N1", Inv), "WorkMix", maintenance.UnplannedPercent));
        rows.Add(new(T("Rpt_Maintenance"), T("Emergency"), maintenance.EmergencyPercent.ToString("N1", Inv), "WorkMix", maintenance.EmergencyPercent));
        rows.AddRange(cost.TopEquipmentByCost.Select(e => new ReportRow(T("Rpt_TopEquipmentByCost"), e.TagNumber, e.Cost.ToString("N0", Inv), "TopEquipmentByCost", (double)e.Cost)));
        rows.AddRange(cost.CostByFunctionalLocation.Select(e => new ReportRow(T("Rpt_CostByFunctionalLocation"), e.GroupName, e.Cost.ToString("N0", Inv), "CostByFunctionalLocation", (double)e.Cost)));
        rows.AddRange(cost.CostByMaintenanceType.Select(e => new ReportRow(T("Rpt_CostByMaintenanceType"), e.GroupName, e.Cost.ToString("N0", Inv), "CostByMaintenanceType", (double)e.Cost)));
        return rows;
    }

    [PEMS.Application.Common.PemsOperation("Kpi", "Tiles", "Reliability.View")]
    public async Task<List<KpiTileRow>> TilesAsync(DateTime? fromDate = null, DateTime? toDate = null)
    {
        var (from, to) = Period(fromDate, toDate);
        var d = await executive.GetAsync(from, to);
        return d.Tiles.Select(t => new KpiTileRow(T("Kpi_Section_" + t.Section), T("Kpi_Name_" + t.Key), t.Value is null ? "" : Number(t.Value.Value, t.Decimals) + Suffix(t.Unit),
            t.Target is null ? "" : (t.Direction == KpiDirections.LowerIsBetter ? "<= " : ">= ") + Number(t.Target.Value, t.Decimals) + Suffix(t.Unit), T("Kpi_Status_" + t.Status), t.Detail ?? "", t.Section, StatusTone(t.Status))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("Kpi", "Overview", "Reliability.View")]
    public async Task<List<KpiOverviewRow>> OverviewAsync(DateTime? fromDate = null, DateTime? toDate = null)
    {
        var (from, to) = Period(fromDate, toDate);
        var d = await executive.GetAsync(from, to);
        return Overview(d.Tiles.Select(t => t.Status), status => T("Kpi_Status_" + status));
    }

    /// <summary>The overview of the baseline executive page: the count of KPIs met, near, missed and without data, in that order, each with its tone.</summary>
    public static List<KpiOverviewRow> Overview(IEnumerable<string> statuses, Func<string, string> label)
    {
        var all = statuses.ToList();
        return new (string Status, string Icon, string IconClass)[]
            {
                (KpiStatuses.Met, "bi-check-circle", "bg-icon-green"), (KpiStatuses.Near, "bi-exclamation-circle", "bg-icon-amber"),
                (KpiStatuses.Missed, "bi-x-circle", "bg-icon-red"), (KpiStatuses.NoData, "bi-question-circle", "bg-icon-slate"),
            }
            .Select(c => new KpiOverviewRow(c.Status, label(c.Status), all.Count(x => x == c.Status), StatusTone(c.Status), c.Icon, c.IconClass)).ToList();
    }

    /// <summary>The colour of a KPI status as at the baseline tile cards: met green, near amber, missed red, otherwise none.</summary>
    public static string StatusTone(string status) => status switch
    {
        KpiStatuses.Met => "success",
        KpiStatuses.Near => "warning",
        KpiStatuses.Missed => "danger",
        _ => "",
    };

    [PEMS.Application.Common.PemsOperation("Kpi", "Breakdown", "Reliability.View")]
    public async Task<List<ReportRow>> BreakdownAsync(DateTime? fromDate = null, DateTime? toDate = null)
    {
        var (from, to) = Period(fromDate, toDate);
        var d = await executive.GetAsync(from, to);
        var rows = d.EquipmentByStatus.Select(s => new ReportRow(T("Rpt_EquipmentByStatus"), s.Name, s.Count.ToString("N0", Inv), "EquipmentByStatus", s.Count)).ToList();
        rows.AddRange(d.TopEquipmentByCost.Select(e => new ReportRow(T("Rpt_TopEquipmentByCost"), e.TagNumber, e.Cost.ToString("N0", Inv), "TopEquipmentByCost", (double)e.Cost)));
        return rows;
    }

    [PEMS.Application.Common.PemsOperation("Kpi", "Targets", "Reliability.View")]
    public async Task<List<KpiTargetRow>> TargetsAsync()
        => (await targets.GetEffectiveAsync()).Select(x => new KpiTargetRow(T("Kpi_Name_" + x.Key), T("Kpi_Section_" + x.Section), x.Direction == KpiDirections.LowerIsBetter ? T("Rpt_LowerIsBetter") : T("Rpt_HigherIsBetter"), x.Unit, x.Target?.ToString("0.####", Inv) ?? "", x.Warn?.ToString("0.####", Inv) ?? "", x.IsCustom ? T("Rpt_Custom") : T("Rpt_Default"))).ToList();

    [PEMS.Application.Common.PemsOperation("Kpi", "TargetChoices", "Reliability.View")]
    public async Task<List<ReportChoiceRow>> TargetChoicesAsync()
        => (await targets.GetEffectiveAsync()).Select(x => new ReportChoiceRow(x.Key, T("Kpi_Name_" + x.Key))).ToList();

    [PEMS.Application.Common.PemsOperation("Kpi", "SaveTarget", "Reliability.Edit")]
    public async Task<KpiSaveResult> SaveTargetAsync(string key, string? target = null, string? warn = null)
    {
        if (!TryParse(target, out var targetValue) || !TryParse(warn, out var warnValue)) return new(false, "Kpi_Err_NotANumber");
        var result = await targets.SaveAsync(key, targetValue, warnValue);
        return result.Success ? new(true, null) : new(false, result.Errors[0].Key);
    }

    private string Label(string name) { var text = loc["Rpt_" + name]; return text.ResourceNotFound ? name : text.Value; }

    private static (DateTime From, DateTime To) Period(DateTime? fromDate, DateTime? toDate)
    {
        var to = (toDate ?? DateTime.Today).Date;
        var from = (fromDate ?? to.AddDays(-29)).Date;
        if (from > to) (from, to) = (to, from);
        if ((to - from).TotalDays > MaxPeriodDays) from = to.AddDays(-MaxPeriodDays);
        return (from, to);
    }

    private static string Number(decimal v, int decimals) => v.ToString("N" + decimals, Inv);
    private static string Suffix(string unit) => unit switch { "%" => "%", "h" => " h", "d" => " d", _ => "" };

    private static bool TryParse(string? text, out decimal? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!decimal.TryParse(text.Trim(), NumberStyles.Number, Inv, out var parsed)) return false;
        value = parsed;
        return true;
    }
}
