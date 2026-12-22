using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Exceptions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;
using PEMS.Web.Security;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Documents;

/// <summary>
/// SCRUM-1330 (W3-D): in the named-function home of the module documents: the operations of the area DocumentPages, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-830: the document pages as operations over the same services as the controllers they replace.
/// Contract: SCRUM-830: the read side (and the two files, the transmittal creation) of the controllers DocumentRegister, VDR (list), MDB, Transmittal, DCC (dashboard), DocumentUpload (project choices) and EngineeringDocumentIntelligence (queue) as operations. The same services and the same scope rule as the controllers (the document register shows a discipline-restricted user only the own discipline); the rights are the ones the controllers needed.
/// </summary>
public sealed class DocumentPagesFunctions(
    IEngineeringDocumentService documents, IExcelExportService excel, ITransmittalService transmittals, IEngineeringDocumentIntelligenceService intelligence,
    IAccessControlService access, ICurrentUserService currentUser, PEMSDbContext context, IStringLocalizer<SharedResource> localizer)
{
    private const int MaxExportRows = 20000;
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static int? Int(string? s) => int.TryParse(s, out var v) ? v : null;

    // ---------------------------------------------------------------- document register (the same discipline scope as DocumentRegisterController)
    private async Task<(bool IsRestricted, int? MyDisciplineId)> ScopeAsync()
    {
        var canViewAll = (await access.AuthorizeForRolesAsync(currentUser.Roles, "EngineeringDocuments", "ViewAllDisciplines")).Allowed;
        var restricted = currentUser.UserId.HasValue && !canViewAll;
        if (!restricted) return (false, null);
        var employeeId = await context.Users.Where(u => u.Id == currentUser.UserId!.Value).Select(u => u.EmployeeId).FirstOrDefaultAsync();
        if (!employeeId.HasValue) return (false, null);
        var employee = await context.Employees.FirstOrDefaultAsync(e => e.EmployeeId == employeeId.Value);
        return employee == null ? (false, null) : (true, employee.DisciplineId);
    }

    private static DocumentRegisterFilter Filter(string? project, string? disciplines, string? status, string? q, int pageSize)
        => new()
        {
            ProjectName = string.IsNullOrWhiteSpace(project) ? null : project,
            Disciplines = (disciplines ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            Status = string.IsNullOrWhiteSpace(status) ? null : status,
            Search = string.IsNullOrWhiteSpace(q) ? null : q,
            Page = 1,
            PageSize = pageSize,
        };

    private string StatusText(string? s)
    {
        var l = localizer[DocumentStatusBadge.ResourceKey(s)];
        return l.ResourceNotFound ? (s ?? "") : l.Value;
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "RegisterList", "DocumentRegister.View")]
    public async Task<List<DocRegisterRow>> RegisterListAsync(string? project = null, string? disciplines = null, string? status = null, string? q = null)
    {
        var (restricted, mine) = await ScopeAsync();
        var (items, _) = await documents.GetRegisterAllMatchingAsync(Filter(project, disciplines, status, q, DocumentRegisterFilter.MaxPageSize), restricted, mine, MaxExportRows);
        return items.Select(d => new DocRegisterRow(d.DocumentId, d.DocumentNo, d.Title, d.DocumentType, d.Area, string.IsNullOrWhiteSpace(d.DisciplineName) ? localizer["Dr_Unassigned"].Value : d.DisciplineName, d.ProjectName, d.RevisionNo, StatusText(d.Status),
            d.IsFrozen, d.CommentStatus, d.DelayDays is > 0 ? d.DelayDays : null, d.CreatedDate)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "RegisterProjects", "DocumentRegister.View")]
    public async Task<List<DocChoice>> RegisterProjectsAsync()
    {
        var (restricted, mine) = await ScopeAsync();
        return (await documents.GetRegisterFilterOptionsAsync(restricted, mine)).Projects.Select(x => new DocChoice(x, x)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "RegisterDisciplines", "DocumentRegister.View")]
    public async Task<List<DocChoice>> RegisterDisciplinesAsync()
    {
        var (restricted, mine) = await ScopeAsync();
        return (await documents.GetRegisterFilterOptionsAsync(restricted, mine)).Disciplines.Select(x => new DocChoice(x, x)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "RegisterStatuses", "DocumentRegister.View")]
    public async Task<List<DocChoice>> RegisterStatusesAsync()
    {
        var (restricted, mine) = await ScopeAsync();
        return (await documents.GetRegisterFilterOptionsAsync(restricted, mine)).Statuses.Select(x => new DocChoice(x, StatusText(x))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "RegisterExport", "DocumentRegister.View")]
    public async Task<DocFileResult> RegisterExportAsync(string? project = null, string? disciplines = null, string? status = null, string? q = null)
    {
        var (restricted, mine) = await ScopeAsync();
        var (items, total) = await documents.GetRegisterAllMatchingAsync(Filter(project, disciplines, status, q, DocumentRegisterFilter.MaxPageSize), restricted, mine, MaxExportRows);
        if (total > MaxExportRows)
            return new(false, $"تعداد مدارک منطبق با فیلتر ({total}) از سقف امن Export ({MaxExportRows}) بیشتر است. لطفاً فیلتر را محدودتر کنید (مثلاً بر اساس پروژه یا دیسیپلین).", [], "", "");
        return new(true, null, excel.ExportDocumentRegister(items), $"DocumentRegister_{DateTime.Now:yyyyMMdd_HHmm}.xlsx", Xlsx);
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "RegisterExportSelected", "DocumentRegister.View")]
    public async Task<DocFileResult> RegisterExportSelectedAsync(string? ids)
    {
        var (restricted, mine) = await ScopeAsync();
        var wanted = (ids ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();   // ids separated by commas (a simple value of the address)
        var selected = await documents.GetRegisterByIdsAsync(wanted, restricted, mine);
        return new(true, null, excel.ExportDocumentRegister(selected), $"DocumentRegister_Selected_{DateTime.Now:yyyyMMdd_HHmm}.xlsx", Xlsx);
    }

    // ---------------------------------------------------------------- engineering documents list
    private static EngineeringDocumentListFilter ListFilter(string? search, string? projectId, string? disciplineId, string? status, string? area, string? minRevisionCount)
        => new() { Search = string.IsNullOrWhiteSpace(search) ? null : search, ProjectId = Int(projectId), DisciplineId = Int(disciplineId), Status = string.IsNullOrWhiteSpace(status) ? null : status, Area = string.IsNullOrWhiteSpace(area) ? null : area, MinRevisionCount = Int(minRevisionCount), Page = 1, PageSize = 100 };

    [PEMS.Application.Common.PemsOperation("DocumentPage", "EngDocsList", "EngineeringDocuments.View")]
    public async Task<List<EngDocRow>> EngDocsListAsync(string? search = null, string? projectId = null, string? disciplineId = null, string? status = null, string? area = null, string? minRevisionCount = null)
    {
        var (restricted, mine) = await ScopeAsync();
        var (items, _) = await documents.GetAllMatchingAsync(ListFilter(search, projectId, disciplineId, status, area, minRevisionCount), restricted, mine, MaxExportRows);
        return items.Select(d => new EngDocRow(d.DocumentId, d.DocumentNo, d.Title, d.ProjectName, d.Area, d.CommentStatus, d.DocumentType, d.DisciplineName, d.RevisionNo, StatusText(d.Status), d.IsFrozen, d.DelayDays is > 0 ? d.DelayDays : null, d.CreatedDate)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "EngDocsCounts", "EngineeringDocuments.View")]
    public async Task<List<EngDocCountsRow>> EngDocsCountsAsync()
    {
        var (restricted, mine) = await ScopeAsync();
        var c = await documents.GetSummaryCountsAsync(restricted, mine);
        return [new EngDocCountsRow(1, c.Total, c.Approved, c.Pending, c.Rejected, c.Frozen, c.Overdue)];
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "EngDocsStatuses", "EngineeringDocuments.View")]
    public Task<List<DocChoice>> EngDocsStatusesAsync()
        => Task.FromResult(new[] { "Draft", "Submitted", "IDC Review", "Checked", "Approved", "Issued", "Rejected", "Revise & Resubmit", "Client Approved" }.Select(s => new DocChoice(s, StatusText(s))).ToList());

    [PEMS.Application.Common.PemsOperation("DocumentPage", "EngDocsExport", "EngineeringDocuments.View")]
    public async Task<DocFileResult> EngDocsExportAsync(string? search = null, string? projectId = null, string? disciplineId = null, string? status = null, string? area = null, string? minRevisionCount = null)
    {
        var (restricted, mine) = await ScopeAsync();
        var (items, total) = await documents.GetAllMatchingAsync(ListFilter(search, projectId, disciplineId, status, area, minRevisionCount), restricted, mine, MaxExportRows);
        if (total > MaxExportRows) return new(false, $"Export limited to {MaxExportRows:N0} rows; the current filter matches {total:N0}. Narrow the filter and try again.", [], "", "");
        return new(true, null, EngineeringDocumentListExport.Build(items), $"EngineeringDocuments_{DateTime.Now:yyyyMMdd}.xlsx", Xlsx);
    }

    // ---------------------------------------------------------------- transmittal creation (the one write left in C#: the snapshot of the official file of each document and the recipient lines)
    /// <summary>One recipient per line of <paramref name="recipients"/>: name | type (External, Internal, Vendor, Client) | organization | yes when a response is required.</summary>
    [PEMS.Application.Common.PemsOperation("DocumentPage", "TransmittalCreate", "Transmittal.Create")]
    public async Task<TransmittalCreateAnswer> TransmittalCreateAsync(string transmittalNo, int projectId, string from, string? to, string purpose, string? description, bool responseRequired, string? recipients, List<int> documentIds)
    {
        var list = new List<TransmittalRecipientInput>();
        foreach (var line in (recipients ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = line.Split('|', StringSplitOptions.TrimEntries);
            if (string.IsNullOrWhiteSpace(p[0])) continue;
            var type = p.Length > 1 && p[1] is "External" or "Internal" or "Vendor" or "Client" ? p[1] : "External";
            list.Add(new TransmittalRecipientInput { Name = p[0], RecipientType = type, Organization = p.Length > 2 && p[2].Length > 0 ? p[2] : null, ResponseRequired = p.Length > 3 && p[3] is "yes" or "Yes" or "true" or "1" });
        }
        if (documentIds == null || documentIds.Count == 0) return new(false, localizer["Please select at least one document."].Value, 0);
        if (list.Count == 0 && string.IsNullOrWhiteSpace(to)) return new(false, localizer["Please add at least one recipient."].Value, 0);
        try
        {
            var id = await transmittals.CreateAsync(transmittalNo, projectId, from, to ?? "", purpose, description, documentIds, responseRequired, list);
            return new(true, null, id);
        }
        catch (PemsException ex) when (ex.Code is "transmittal-code-required" or "transmittal-code-duplicate" or "transmittal-documents-held")
        {
            var key = ex.Code switch { "transmittal-code-required" => "Transmittal_CreateCodeRequired", "transmittal-code-duplicate" => "Transmittal_CreateCodeDuplicate", _ => "Transmittal_CreateDocumentsHeld" };
            return new(false, localizer[key].Value, 0);
        }
    }

    // ---------------------------------------------------------------- document control center
    [PEMS.Application.Common.PemsOperation("DocumentPage", "DccCounts", "DCC.View")]
    public async Task<List<DccCountsRow>> DccCountsAsync()
    {
        var pending = await context.EngineeringDocuments.CountAsync(x => x.IsActive && x.Status == "Approved");
        var unlinked = await context.Letters.CountAsync(l => l.IsActive && l.LetterType == "Incoming" && l.RelatedDocumentId == null && l.RelatedMRId == null && !l.Links.Any());
        return [new DccCountsRow(1, pending, unlinked)];
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "DccUnlinked", "DCC.View")]
    public async Task<List<DccLetterRow>> DccUnlinkedAsync()
        => await context.Letters.AsNoTracking().Where(l => l.IsActive && l.LetterType == "Incoming" && l.RelatedDocumentId == null && l.RelatedMRId == null && !l.Links.Any())
            .OrderByDescending(l => l.LetterDate).Take(15).Select(l => new DccLetterRow(l.LetterId, l.LetterNumber, l.Sender, l.Subject, l.LetterDate, "")).ToListAsync();

    [PEMS.Application.Common.PemsOperation("DocumentPage", "DccRecent", "DCC.View")]
    public async Task<List<DccLetterRow>> DccRecentAsync()
        => (await context.Letters.AsNoTracking().Where(l => l.IsActive && l.LetterType == "Incoming").OrderByDescending(l => l.LetterDate).Take(10)
            .Select(l => new { l.LetterId, l.LetterNumber, l.Sender, l.Subject, l.LetterDate, l.RelatedDocumentId, l.RelatedMRId }).ToListAsync())
            .Select(l => new DccLetterRow(l.LetterId, l.LetterNumber, l.Sender, l.Subject, l.LetterDate, l.RelatedDocumentId != null ? localizer["مدرک"].Value : l.RelatedMRId != null ? "MR" : localizer["وصل‌نشده"].Value)).ToList();

    // ---------------------------------------------------------------- document intelligence review
    private async Task<DocumentIntelligenceDetailDto?> DetailAsync(int id) => await intelligence.GetDetailAsync(id);

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewHead", "EngineeringDocuments.View")]
    public async Task<List<ReviewHeadRow>> ReviewHeadAsync(int id)
        => await DetailAsync(id) is { } d ? [new ReviewHeadRow(d.DocumentId, d.DocumentNo, d.Title, d.AIWorkflowStage, d.Status, d.AIProcessingStatus)] : [];

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewStages", "EngineeringDocuments.View")]
    public async Task<List<ReviewStageRow>> ReviewStagesAsync(int id)
        => await DetailAsync(id) is { } d ? new[] { "UnderReview", "CommentOpen", "Revision", "Approved", "KnowledgeBase" }.Select(s => new ReviewStageRow(s, s == d.AIWorkflowStage)).ToList() : [];

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewClassifications", "EngineeringDocuments.View")]
    public async Task<List<ReviewClassificationRow>> ReviewClassificationsAsync(int id)
        => await DetailAsync(id) is { } d ? d.Classifications.Select(c => new ReviewClassificationRow(c.AIDocumentClassificationId, c.ConfidenceScore.ToString("P0"), c.ReviewStatus, c.PredictedDisciplineCode, c.PredictedVendorName, c.PredictedMRNumber, c.PredictedRevisionNo, c.PredictedIssuePurpose, c.PredictedDocumentType,
            c.ReviewStatus == "Draft", string.IsNullOrEmpty(c.PredictedVendorName) ? "" : "true", string.IsNullOrEmpty(c.PredictedMRNumber) ? "" : "true", string.IsNullOrEmpty(c.PredictedRevisionNo) ? "" : "true", string.IsNullOrEmpty(c.PredictedIssuePurpose) ? "" : "true")).ToList() : [];

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewTags", "EngineeringDocuments.View")]
    public async Task<List<ReviewTagRow>> ReviewTagsAsync(int id)
        => await DetailAsync(id) is { } d ? d.TagLinks.Select(t => new ReviewTagRow(t.EngineeringDocumentTagLinkId, t.TagNumber, t.IsAIProposed ? "AI Proposed" : "Manual", t.ReviewStatus, t.Confidence?.ToString("P0") ?? "", t.IsAIProposed && t.ReviewStatus == "Draft")).ToList() : [];

    [PEMS.Application.Common.PemsOperation("DocumentPage", "ReviewComments", "EngineeringDocuments.View")]
    public async Task<List<ReviewCommentRow>> ReviewCommentsAsync(int id)
        => await DetailAsync(id) is { } d ? d.Comments.Select(c => new ReviewCommentRow(c.EngineeringDocumentCommentId, c.CommentText, c.RaisedByName, c.RaisedDate, c.ActionStatus, c.ResponseText, string.IsNullOrEmpty(c.ResponseText))).ToList() : [];

    // ---------------------------------------------------------------- upload and intelligence

    [PEMS.Application.Common.PemsOperation("DocumentPage", "IntelligenceCounts", "EngineeringDocuments.View")]
    public async Task<List<IntelligenceCountsRow>> IntelligenceCountsAsync()
    {
        var d = await intelligence.GetDashboardAsync();
        return [new IntelligenceCountsRow(1, d.TotalDocuments, d.PendingClassificationReview, d.PendingTagLinkReview, d.OpenComments)];
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "IntelligenceStages", "EngineeringDocuments.View")]
    public async Task<List<IntelligenceStageRow>> IntelligenceStagesAsync()
    {
        var d = await intelligence.GetDashboardAsync();
        var i = 0;
        return new[] { "Uploaded", "AIProcessing", "Classified", "DisciplineAssigned", "UnderReview", "CommentOpen", "Revision", "Approved", "KnowledgeBase" }.Select(s => new IntelligenceStageRow(++i, s, d.ByStage.TryGetValue(s, out var c) ? c : 0)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("DocumentPage", "IntelligencePending", "EngineeringDocuments.View")]
    public async Task<List<IntelligencePendingRow>> IntelligencePendingAsync()
        => (await intelligence.GetPendingReviewAsync()).Select(d => new IntelligencePendingRow(d.DocumentId, d.DocumentNo, d.Title, d.AIWorkflowStage, d.Classifications.Count(c => c.ReviewStatus == "Draft"), d.TagLinks.Count(t => t.IsAIProposed && t.ReviewStatus == "Draft"))).ToList();
}
