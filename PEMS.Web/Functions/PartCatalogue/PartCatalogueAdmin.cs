using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Areas.Warehouse.Models;
using PEMS.Web.Resources;

namespace PEMS.Web.Functions.PartCatalogue;

public sealed record PcAdminCountRow(string Key, int Count);
/// <summary>SCRUM-947: one line of the baseline resolver diagnosis: the state, a selected or eligible person, or a person left out with the reason.</summary>
public sealed record PcAdminPreviewLine(string Kind, string Name, string Detail);
public sealed record PcAdminSettingsRow(string PartNoGenerationMethod, string PartNoFormat, DateTime? ModifiedDate, string ModifiedBy, bool IsPersisted);
public sealed record PcAdminSectionGroupLine(int MapId, string Section, string Group, bool NeedsConfirmation);
public sealed record PcAdminApproverLine(int AssignmentId, string StepKey, string Employee);
public sealed record PcAdminResponsibilityLine(int Id, string Key, string Name, string Kind, string RequiredAction, string Role, string ScopeType, string ScopeValue, int? ManagerLevel, string Strategy, bool IsActive, string Positions);
public sealed record PcAdminCommodityResponsibleLine(int Id, string ResponsibilityKey, string Group, string Position, string Employee, int Priority, bool IsActive);
public sealed record PcAdminFindingLine(string Severity, string Code, string ResponsibilityKey, string Message);
public sealed record PcAdminStageLine(string Name, int Order, string ResponsibilityKey, string EntryCondition);

/// <summary>
/// SCRUM-1336 (W4-S): in the named-function home of the module part-catalogue: the operations of the area PartCatalogueAdmin, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-658: what PartCatalogueAdminController showed and did, as operations over the Part Catalogue admin, lookup and settings services.
/// Contract: The Part Catalogue administration (SCRUM-658) as operations: the overview (settings, sections and their commodity groups, workflow steps and approvers, group maps, responsibilities, findings) as read operations, the diagnosis of who would be resolved for a responsibility and the two lookups of the page as file-host answers, and every command of the old controller (settings, the reference imports, sections, group maps, steps, approvers, responsibilities, commodity responsibles). Every operation checks the PartCatalogue Admin action like the controller did (the services check it again). The service messages are shown as text of the page language.
/// </summary>
public sealed class PartCatalogueAdminFunctions(IPartCatalogueAdminService admin, IPartCatalogueLookupService lookups, IPartCatalogueSettingsService settings, IRoleModuleActionService actions,
    IStringLocalizer<SharedResource> localizer)
{
    private const long MaxImportBytes = 15L * 1024 * 1024;

    // the administration needs no employee record (a system admin without one is fine): the Admin permission decides
    private async Task<PcActor> ActorAsync(List<string> roles, int? employeeId, int? userId)
    {
        if (!await actions.HasActionAsync(roles, "PartCatalogue", "Admin")) throw new UnauthorizedAccessException();
        return new PcActor(employeeId ?? 0, userId, roles);
    }

    private async Task<PcAdminOverview> OverviewAsync(List<string> roles, int? employeeId, int? userId)
    {
        var overview = await admin.GetOverviewAsync(await ActorAsync(roles, employeeId, userId));
        return overview.Allowed && overview.Overview is not null ? overview.Overview : throw new UnauthorizedAccessException();
    }

    private (bool Success, string? Error) Back(PcResult r) => r.Success ? (true, null) : (false, string.Join(" | ", PcMessages.FormatAll(localizer, r.Errors)));

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "Counts")]
    public async Task<List<PcAdminCountRow>> CountsAsync(List<string> userRoles, int? employeeId, int? userId) => (await OverviewAsync(userRoles, employeeId, userId)).Counts.Select(c => new PcAdminCountRow(c.Key, c.Value)).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "Settings")]
    public async Task<List<PcAdminSettingsRow>> SettingsAsync(List<string> userRoles, int? employeeId, int? userId)
    {
        await ActorAsync(userRoles, employeeId, userId);
        var s = await settings.GetAsync();
        return [new PcAdminSettingsRow(s.PartNoGenerationMethod, s.PartNoFormat ?? "", s.ModifiedDate, s.ModifiedBy ?? "", s.IsPersisted)];
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "SectionGroups")]
    public async Task<List<PcAdminSectionGroupLine>> SectionGroupsAsync(List<string> userRoles, int? employeeId, int? userId)
        => (await OverviewAsync(userRoles, employeeId, userId)).Sections.SelectMany(s => s.Groups.Select(g => new PcAdminSectionGroupLine(g.MapId, s.Code, g.GroupText, g.NeedsConfirmation))).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "Approvers")]
    public async Task<List<PcAdminApproverLine>> ApproversAsync(List<string> userRoles, int? employeeId, int? userId)
        => (await OverviewAsync(userRoles, employeeId, userId)).Steps.SelectMany(s => s.Approvers.Select(a => new PcAdminApproverLine(a.Id, s.StepKey, a.EmployeeName))).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "Responsibilities")]
    public async Task<List<PcAdminResponsibilityLine>> ResponsibilitiesAsync(List<string> userRoles, int? employeeId, int? userId)
        => (await OverviewAsync(userRoles, employeeId, userId)).Responsibilities.Select(r => new PcAdminResponsibilityLine(r.Id, r.Key, r.DisplayName, r.Kind, r.RequiredAction ?? "", r.RoleName ?? "", r.ScopeType, r.ScopeValue ?? "", r.ManagerLevel, r.Strategy, r.IsActive,
            string.Join(", ", r.Positions.Select(p => $"{p.Title} ({p.Priority})")))).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "CommodityResponsibles")]
    public async Task<List<PcAdminCommodityResponsibleLine>> CommodityResponsiblesAsync(List<string> userRoles, int? employeeId, int? userId)
        => (await OverviewAsync(userRoles, employeeId, userId)).CommodityResponsibles.Select(c => new PcAdminCommodityResponsibleLine(c.Id, c.ResponsibilityKey, c.GroupText, c.PositionTitle ?? "", c.EmployeeName ?? "", c.Priority, c.IsActive)).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "Findings")]
    public async Task<List<PcAdminFindingLine>> FindingsAsync(List<string> userRoles, int? employeeId, int? userId)
        => (await OverviewAsync(userRoles, employeeId, userId)).Findings.Select(f => new PcAdminFindingLine(f.Severity, f.Code, f.ResponsibilityKey, f.Message)).ToList();

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "WorkflowStages")]
    public async Task<List<PcAdminStageLine>> WorkflowStagesAsync(List<string> userRoles, int? employeeId, int? userId)
        => (await OverviewAsync(userRoles, employeeId, userId)).WorkflowStages.Select(w => new PcAdminStageLine(w.Name, w.Order, w.ResponsibilityKey ?? "", w.EntryCondition ?? "")).ToList();

    /// <summary>Who is eligible for a responsibility (and who was removed and why) for a requester and a commodity group, as JSON.</summary>
    /// <summary>SCRUM-947: the resolver diagnosis as rows (state, selected, eligible, excluded) for the diagnosis page; empty until a responsibility and a requester are chosen.</summary>
    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "PreviewLines")]
    public async Task<List<PcAdminPreviewLine>> PreviewLinesAsync(List<string> userRoles, int? employeeId, int? userId, string? key = null, int? requesterEmployeeId = null, int? commodityGroupId = null)
    {
        var actor = await ActorAsync(userRoles, employeeId, userId);
        if (string.IsNullOrWhiteSpace(key) || requesterEmployeeId is not > 0) return [];
        var r = await admin.PreviewResolutionAsync(key, requesterEmployeeId.Value, commodityGroupId, actor);
        if (r is null) return [];
        var detail = string.Join(" · ", new[] { r.Detail, r.SkipReason, r.OrganizationIssue }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var lines = new List<PcAdminPreviewLine> { new("State", r.State, detail) };
        lines.AddRange(r.Candidates.Select(c => new PcAdminPreviewLine(r.SelectedEmployeeIds.Contains(c.EmployeeId) ? "Selected" : "Eligible", c.EmployeeName, c.Reason)));
        lines.AddRange(r.Excluded.Select(x => new PcAdminPreviewLine("Excluded", x.EmployeeName, $"{x.Code}: {x.Detail}")));
        return lines;
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "Preview")]
    public async Task<object?> PreviewAsync(List<string> userRoles, int? employeeId, int? userId, string key, int requesterEmployeeId, int? commodityGroupId = null)
        => await admin.PreviewResolutionAsync(key, requesterEmployeeId, commodityGroupId, await ActorAsync(userRoles, employeeId, userId));

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "CommodityGroups")]
    public async Task<object?> CommodityGroupsAsync(List<string> userRoles, string? q = null)
    {
        await ActorAsync(userRoles, null, null);
        return await lookups.SearchCommodityGroupsAsync(q);
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "Employees")]
    public async Task<object?> EmployeesAsync(List<string> userRoles, string? q = null)
    {
        await ActorAsync(userRoles, null, null);
        return await admin.SearchEmployeesAsync(q);
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "SaveSettings")]
    public async Task<(bool Success, string? Error)> SaveSettingsAsync(List<string> userRoles, int? employeeId, int? userId, string? partNoGenerationMethod, string? partNoFormat)
    {
        var actor = await ActorAsync(userRoles, employeeId, userId);
        return Back(await settings.SaveAsync(partNoGenerationMethod, partNoFormat, (await settings.GetAsync()).RowVersion, actor));
    }

    /// <summary>Imports a reference workbook: kind is TechnicalClass, CommodityGroup, ProductFamily, Manufacturer or Supplier.</summary>
    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "Import")]
    public async Task<(bool Success, string? Error)> ImportAsync(List<string> userRoles, int? employeeId, int? userId, string kind, byte[] file)
    {
        var actor = await ActorAsync(userRoles, employeeId, userId);
        if (file is null || file.Length == 0 || file.Length > MaxImportBytes) return (false, localizer["Pc_Err_ImportFile"].Value);
        await using var stream = new MemoryStream(file);
        var result = kind switch
        {
            "TechnicalClass" => await admin.ImportTechnicalClassesAsync(stream, actor),
            "CommodityGroup" => await admin.ImportCommodityGroupsAsync(stream, actor),
            "ProductFamily" => await admin.ImportProductFamiliesAsync(stream, actor),
            "Manufacturer" or "Supplier" => await admin.ImportNameListAsync(kind, stream, actor),
            _ => new PcImportResult { Kind = kind, Errors = { "Pc_Err_InvalidReference" } }
        };
        if (result.Errors.Count > 0 && result.Added + result.Updated == 0)
            return (false, string.Join(" | ", result.Errors.Take(5).Select(e => e.StartsWith("Pc_", StringComparison.Ordinal) ? localizer[e].Value : e)));
        return (true, null);
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "AddApprover")]
    public async Task<(bool Success, string? Error)> AddApproverAsync(List<string> userRoles, int? employeeId, int? userId, string stepKey, int approverEmployeeId)
        => Back(await admin.AddApproverAsync(stepKey, approverEmployeeId, await ActorAsync(userRoles, employeeId, userId)));

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "SaveResponsibility")]
    public async Task<(bool Success, string? Error)> SaveResponsibilityAsync(List<string> userRoles, int? employeeId, int? userId, PcResponsibilityInput input)
        => Back(await admin.SaveResponsibilityAsync(input, await ActorAsync(userRoles, employeeId, userId)));

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "AddCommodityResponsible")]
    public async Task<(bool Success, string? Error)> AddCommodityResponsibleAsync(List<string> userRoles, int? employeeId, int? userId, string responsibilityKey, int commodityGroupId, int? positionId, int? responsibleEmployeeId, int priority = 1)
        => Back(await admin.AddCommodityResponsibleAsync(responsibilityKey, commodityGroupId, positionId, responsibleEmployeeId, priority, await ActorAsync(userRoles, employeeId, userId)));

    [PEMS.Application.Common.PemsOperation("PartCatalogueAdmin", "RemoveCommodityResponsible")]
    public async Task<(bool Success, string? Error)> RemoveCommodityResponsibleAsync(List<string> userRoles, int? employeeId, int? userId, int id)
        => Back(await admin.RemoveCommodityResponsibleAsync(id, await ActorAsync(userRoles, employeeId, userId)));
}
