using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Areas.Warehouse.Models;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;

namespace PEMS.Web.Functions.PartCatalogue;

/// <summary>One counted line of the report (status, step, age).</summary>
public sealed record PcReportCountRow(string Key, string Label, string LabelFa, int Count);

public sealed record PcReportMonthRow(string Month, int Created, int Completed);

/// <summary>The pipeline totals of the report (one row).</summary>
public sealed record PcReportSummaryRow(int Total, int Add, int Change, int Open, int CompletedInPeriod, int PartNumbersRegisteredInPeriod, double? AverageDaysToComplete, double? MedianDaysToComplete, DateTime? PeriodStart, DateTime? PeriodEnd, bool SeesAll, bool Truncated);

/// <summary>One equipment of the report with its part catalogue counts.</summary>
public sealed record PcReportEquipmentLine(string EquipmentKey, string Tag, string Name, bool InRegister, int Requests, int RegisteredPartNumbers, int InProgress, int Critical);

/// <summary>A file of the Part Catalogue (a workbook): served by the file host.</summary>
/// <summary>SCRUM-947: one technical class the free format text points to (the resolved class, or one of the candidates).</summary>
public sealed record PcClassSuggestionRow(int Id, string Code, string Text);
/// <summary>SCRUM-947: one existing part that matches the part numbers of a request (the baseline duplicate check, read only).</summary>
public sealed record PcDuplicateLine(string PartNumber, string MatchedOn, string Description, string Manufacturer, string ManufacturerPartNumber, string Source);
/// <summary>SCRUM-947: one manufacturer whose name equals (Exact) or resembles (Similar) the typed new manufacturer name.</summary>
public sealed record PcManufacturerMatchLine(string Name, string Match);
public sealed record PcFileResult(bool Success, string? Error, byte[] Bytes, string FileName, string ContentType);

/// <summary>
/// SCRUM-1336 (W4-S): in the named-function home of the module part-catalogue: the operations of the area PartCatalogue, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-659, 660, 661: what the Part Catalogue lookup, dedup and report controllers answered, as operations; the services and the workbook builder are the same.
/// Contract: The machine answers and the reports of the Part Catalogue (SCRUM-659, 660, 661) as operations served by the file host: the lookups and the duplicate checks that the request form scripts call (the same services, the same JSON; the old addresses redirect to /x/{key}), and the report with its workbook. Each is allowed to the users the old controller allowed (any Part Catalogue action for the lookups and checks; View, Review, Approve or Admin for the reports); a user without any gets a refusal.
/// </summary>
public sealed class PartCatalogueFunctions(IPartCatalogueLookupService lookups, IPartCatalogueDuplicateService duplicates, IPartCatalogueReportService reports, IRoleModuleActionService actions,
    IStringLocalizer<SharedResource> localizer, PEMSDbContext context)
{
    private static readonly string[] AnyAction = ["Create", "View", "Review", "Approve", "Admin"];
    private static readonly string[] ReportActions = ["View", "Review", "Approve", "Admin"];
    private static readonly string[] Tabs = ["summary", "people", "activity", "equipment", "parts", "stages"];

    private async Task RequireAsync(List<string> roles, string[] allowed)
    {
        foreach (var a in allowed) if (await actions.HasActionAsync(roles, "PartCatalogue", a)) return;
        throw new UnauthorizedAccessException();
    }

    // ---- lookups
    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "TechnicalClasses")]
    public async Task<object?> TechnicalClassesAsync(List<string> userRoles, string? q = null) { await RequireAsync(userRoles, AnyAction); return await lookups.SearchTechnicalClassesAsync(q); }
    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "TechnicalClass")]
    public async Task<object?> TechnicalClassAsync(List<string> userRoles, int id) { await RequireAsync(userRoles, AnyAction); return await lookups.GetTechnicalClassAsync(id); }

    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "ResolveTechnicalClass")]
    public async Task<object?> ResolveTechnicalClassAsync(List<string> userRoles, string? text = null)
    {
        await RequireAsync(userRoles, AnyAction);
        return await lookups.ResolveTechnicalClassAsync(text != null && text.Length > PEMS.Application.PartCatalogue.TechnicalClassMatcher.MaxTextLength ? text[..PEMS.Application.PartCatalogue.TechnicalClassMatcher.MaxTextLength] : text);
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "Manufacturers")]
    public async Task<object?> ManufacturersAsync(List<string> userRoles, string? q = null) { await RequireAsync(userRoles, AnyAction); return await lookups.SearchManufacturersAsync(q); }
    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "Suppliers")]
    public async Task<object?> SuppliersAsync(List<string> userRoles, string? q = null) { await RequireAsync(userRoles, AnyAction); return await lookups.SearchSuppliersAsync(q); }
    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "Equipment")]
    public async Task<object?> EquipmentAsync(List<string> userRoles, string? q = null) { await RequireAsync(userRoles, AnyAction); return await lookups.SearchEquipmentAsync(q); }
    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "Group1")]
    public async Task<object?> Group1Async(List<string> userRoles, int? sectionId = null) { await RequireAsync(userRoles, AnyAction); return await lookups.GetCommodityGroup1Async(sectionId); }
    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "Group2")]
    public async Task<object?> Group2Async(List<string> userRoles, int? group1Id = null) { await RequireAsync(userRoles, AnyAction); return await lookups.GetCommodityGroup2Async(group1Id); }

    // SCRUM-947: the same answers as rows, for the form field suggest and check inputs (GridPage items)
    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "ClassSuggestions")]
    public async Task<List<PcClassSuggestionRow>> ClassSuggestionsAsync(List<string> userRoles, string? text = null)
    {
        await RequireAsync(userRoles, AnyAction);
        if (string.IsNullOrWhiteSpace(text)) return [];
        var max = PEMS.Application.PartCatalogue.TechnicalClassMatcher.MaxTextLength;
        var r = await lookups.ResolveTechnicalClassAsync(text.Length > max ? text[..max] : text);
        var items = r.Resolved is not null ? new List<PcLookupItem> { r.Resolved } : r.Candidates;
        return items.Select(c => new PcClassSuggestionRow(c.Id, c.Code, c.Text)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "ManufacturerMatches")]
    public async Task<List<PcManufacturerMatchLine>> ManufacturerMatchesAsync(List<string> userRoles, string? name = null)
    {
        await RequireAsync(userRoles, AnyAction);
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 2) return [];
        var (exact, similar) = await lookups.CheckManufacturerNameAsync(name.Trim());
        return exact.Select(x => new PcManufacturerMatchLine(x, "Exact")).Concat(similar.Select(x => new PcManufacturerMatchLine(x, "Similar"))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueDedup", "DuplicateLines")]
    public async Task<List<PcDuplicateLine>> DuplicateLinesAsync(List<string> userRoles, string? manufacturerPartNumber = null, string? supplierPartNumber = null, int? manufacturerId = null, string? newManufacturerName = null, int? excludeRequestId = null)
    {
        await RequireAsync(userRoles, AnyAction);
        if (string.IsNullOrWhiteSpace(manufacturerPartNumber) && string.IsNullOrWhiteSpace(supplierPartNumber)) return [];
        var r = await duplicates.FindDuplicateCandidatesAsync(new PcDuplicateProbe { ManufacturerPartNumber = manufacturerPartNumber, SupplierPartNumber = supplierPartNumber, ManufacturerId = manufacturerId, NewManufacturerName = newManufacturerName, ExcludeRequestId = excludeRequestId });
        return r.Candidates.Select(h => new PcDuplicateLine(h.PartNumber, h.MatchedOn, h.Description ?? "", h.ManufacturerName ?? "", h.ManufacturerPartNumber ?? "", h.Source)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueLookup", "CheckManufacturer")]
    public async Task<object?> CheckManufacturerAsync(List<string> userRoles, string? name = null)
    {
        await RequireAsync(userRoles, AnyAction);
        var (exact, similar) = await lookups.CheckManufacturerNameAsync(name ?? string.Empty);
        return new { exact, similar };
    }

    // ---- duplicate checks
    [PEMS.Application.Common.PemsOperation("PartCatalogueDedup", "ExistingParts")]
    public async Task<object?> ExistingPartsAsync(List<string> userRoles, string? q = null) { await RequireAsync(userRoles, AnyAction); return await duplicates.SearchExistingPartsAsync(q); }

    [PEMS.Application.Common.PemsOperation("PartCatalogueDedup", "DuplicateCandidates")]
    public async Task<object?> DuplicateCandidatesAsync(List<string> userRoles, string? manufacturerPartNumber = null, string? supplierPartNumber = null, int? manufacturerId = null, string? newManufacturerName = null, int? excludeRequestId = null)
    {
        await RequireAsync(userRoles, AnyAction);
        return await duplicates.FindDuplicateCandidatesAsync(new PcDuplicateProbe { ManufacturerPartNumber = manufacturerPartNumber, SupplierPartNumber = supplierPartNumber, ManufacturerId = manufacturerId, NewManufacturerName = newManufacturerName, ExcludeRequestId = excludeRequestId });
    }

    // ---- the report
    private async Task<PartCatalogueReportDto> ReportAsync(List<string> roles, string userName, string? period, DateTime? from, DateTime? to, int? sectionId, string? requestType, string? status, int? employeeId, int? equipmentId, string? tab = null)
    {
        await RequireAsync(roles, ReportActions);
        var user = string.IsNullOrEmpty(userName) ? null : await context.Users.AsNoTracking().Where(u => u.UserName == userName).Select(u => new { u.Id, u.EmployeeId }).FirstOrDefaultAsync();
        // reports only read: a user without an employee record still sees what the permission allows (employee 0 owns and approves no request)
        var actor = new PcActor(user?.EmployeeId ?? 0, user?.Id, roles);
        var filter = new PartCatalogueReportFilter
        {
            Period = !string.IsNullOrWhiteSpace(period) && PartCatalogueReportPeriods.Values.Contains(period) ? period : PartCatalogueReportPeriods.ThisYear, From = from, To = to, SectionId = sectionId,
            RequestType = string.IsNullOrWhiteSpace(requestType) ? null : requestType, Status = string.IsNullOrWhiteSpace(status) ? null : status, EmployeeId = employeeId, EquipmentId = equipmentId, Tab = tab != null && Tabs.Contains(tab) ? tab : "summary"
        };
        return await reports.GetReportAsync(filter, actor);
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "Summary")]
    public async Task<List<PcReportSummaryRow>> ReportSummaryAsync(List<string> userRoles, string userName, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
    {
        var r = await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId);
        var p = r.Pipeline;
        return [new PcReportSummaryRow(p.Total, p.Add, p.Change, p.Open, p.CompletedInPeriod, p.PartNumbersRegisteredInPeriod, p.AverageDaysToComplete, p.MedianDaysToComplete, r.PeriodStart, r.PeriodEnd, r.SeesAll, r.Truncated)];
    }

    private static List<PcReportCountRow> Counts(IEnumerable<PcReportCount> c) => c.Select(x => new PcReportCountRow(x.Key, x.Label, x.LabelFa, x.Count)).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "ByStatus")]
    public async Task<List<PcReportCountRow>> ReportByStatusAsync(List<string> userRoles, string userName, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
        => Counts((await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId)).Pipeline.ByStatus);

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "ByStep")]
    public async Task<List<PcReportCountRow>> ReportByStepAsync(List<string> userRoles, string userName, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
        => Counts((await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId)).Pipeline.ByStep);

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "OpenAge")]
    public async Task<List<PcReportCountRow>> ReportOpenAgeAsync(List<string> userRoles, string userName, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
        => Counts((await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId)).Pipeline.OpenAge);

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "Months")]
    public async Task<List<PcReportMonthRow>> ReportMonthsAsync(List<string> userRoles, string userName, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
        => (await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId)).Pipeline.Months.Select(m => new PcReportMonthRow(m.Month, m.Created, m.Completed)).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "People")]
    public async Task<List<PcReportPersonRow>> ReportPeopleAsync(List<string> userRoles, string userName, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
        => (await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId)).Activity.People;

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "Activity")]
    public async Task<List<PcReportActivityRow>> ReportActivityAsync(List<string> userRoles, string userName, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
        => (await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId)).Activity.Rows.Take(PcReportViewModel.PageRows).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "Equipment")]
    public async Task<List<PcReportEquipmentLine>> ReportEquipmentAsync(List<string> userRoles, string userName, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
        => (await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId)).Equipment.Equipment
            .Select(e => new PcReportEquipmentLine(e.EquipmentKey, e.EquipmentTag ?? "", e.EquipmentName ?? "", e.InRegister, e.Requests, e.RegisteredPartNumbers, e.InProgress, e.Critical)).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "Parts")]
    public async Task<List<PcReportEquipmentPartRow>> ReportPartsAsync(List<string> userRoles, string userName, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
        => (await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId)).Equipment.Parts.Take(PcReportViewModel.PageRows).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "Employees")]
    public async Task<List<ReportChoiceRow>> ReportEmployeesAsync(List<string> userRoles, string userName)
        => (await ReportAsync(userRoles, userName, null, null, null, null, null, null, null, null)).Employees.Select(e => new ReportChoiceRow(e.Id.ToString(CultureInfo.InvariantCulture), e.Text)).ToList();

    /// <summary>The whole workbook, or one tab's sheet (people, activity, equipment, parts, stages).</summary>
    [PEMS.Application.Common.PemsOperation("PartCatalogueReport", "Export")]
    public async Task<PcFileResult> ReportExportAsync(List<string> userRoles, string userName, string culture, string? sheet = null, string? period = null, DateTime? from = null, DateTime? to = null, int? sectionId = null, string? requestType = null, string? status = null, int? employeeId = null, int? equipmentId = null)
    {
        var report = await ReportAsync(userRoles, userName, period, from, to, sectionId, requestType, status, employeeId, equipmentId);
        var bytes = PartCatalogueReportExport.Build(report, new PartCatalogueReportTexts(localizer, culture == "fa"), sheet);
        return new PcFileResult(true, null, bytes, $"PartCatalogueReport-{(string.IsNullOrEmpty(sheet) ? "all" : sheet)}-{DateTime.Now:yyyyMMdd}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }
}
