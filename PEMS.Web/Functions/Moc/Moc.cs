using Microsoft.EntityFrameworkCore;
using PEMS.Application.Common;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using System.Globalization;
using PEMS.Web.Services;

namespace PEMS.Web.Functions.Moc;

public sealed record MocRow(int MocId, string MocNumber, string Title, string Discipline, string ChangeType, string RiskLevel, string Status);
public sealed record MocCountRow(int Total, int Open, int HighRiskOpen);
public sealed record MocHeadRow(int MocId, string MocNumber, string Title, string Status, string ChangeType, string RiskLevel, string Description, string Reason, string Project, string Discipline, string RelatedDocument, string RelatedEquipment, DateTime RequestedDate,
    DateTime? TemporaryExpiryDate, string RiskAssessmentText, DateTime? RiskAssessedDate, DateTime? ApprovedDate, string RejectionReason, string ImplementationPlan, DateTime? ImplementedDate, bool DocumentsUpdated, string UpdatedDocumentsNote, bool TrainingRequired,
    bool TrainingCompleted, DateTime? ClosedDate, string WorkflowStage);
public sealed record MocAttachmentRow(int AttachmentId, string FileName, long FileSize, DateTime UploadDate);

/// <summary>
/// SCRUM-1319 (W1-M, G-NF): in the named-function home of the module moc: the MOC list, details, counts and attachments (same operations, permissions and texts); the MOC commands are the operations of IMOCService.
/// Was: SCRUM-720: the list, details and attachment upload of MOCController (it used the context inline), as operations.
/// Contract: Management of change (SCRUM-720) as operations: the list with its filters and counts, the details with the attachments and the running workflow stage, the choices, a new MOC (service attribute) and an attachment upload. The workflow steps (risk assessment, approve, reject, implementation, documents, training, close) were already actions.
/// </summary>
public sealed class MocFunctions(PEMSDbContext context, IFileStorageService storage)
{
    /// <summary>SCRUM-1319: a message in the language of the request (fa as before, en for an English user).</summary>
    private static string Say(string fa, string en) => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;


    private IQueryable<MOC> Filtered(string? riskLevel, string? status, int? projectId)
    {
        var query = context.MOCs.AsNoTracking().Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(riskLevel)) query = query.Where(x => x.RiskLevel == riskLevel);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        if (projectId.HasValue) query = query.Where(x => x.ProjectId == projectId.Value);
        return query;
    }

    [PemsOperation("MocPage", "List")]
    public async Task<List<MocRow>> ListAsync(string? riskLevel = null, string? status = null, int? projectId = null)
        => await Filtered(riskLevel, status, projectId).OrderByDescending(x => x.RequestedDate).ThenByDescending(x => x.MOCId).Take(500)
            .Select(x => new MocRow(x.MOCId, x.MOCNumber, x.Title, x.Discipline != null ? x.Discipline.Name : "", x.ChangeType, x.RiskLevel, x.Status)).ToListAsync();

    [PemsOperation("MocPage", "Counts")]
    public async Task<List<MocCountRow>> CountsAsync(string? riskLevel = null, string? status = null, int? projectId = null)
    {
        var q = Filtered(riskLevel, status, projectId);
        return [new MocCountRow(await q.CountAsync(), await q.CountAsync(x => x.Status != "Closed" && x.Status != "Rejected"), await q.CountAsync(x => x.RiskLevel == "High" && x.Status != "Closed" && x.Status != "Rejected"))];
    }

    [PemsOperation("MocPage", "Head")]
    public async Task<List<MocHeadRow>> HeadAsync(int id)
    {
        var x = await context.MOCs.AsNoTracking().Include(m => m.Discipline).Include(m => m.Project).Include(m => m.RelatedDocument).Include(m => m.RelatedEquipment).FirstOrDefaultAsync(m => m.MOCId == id);
        if (x is null) return [];
        var stage = await context.WorkflowInstances.AsNoTracking().Where(w => w.Module == "MOC" && w.BusinessObjectType == "MOC" && w.BusinessObjectId == id).OrderByDescending(w => w.StartDate)
            .Select(w => w.Status == "Running" && w.CurrentStage != null ? w.CurrentStage.Name : "").FirstOrDefaultAsync();
        return [new MocHeadRow(x.MOCId, x.MOCNumber, x.Title, x.Status, x.ChangeType, x.RiskLevel, x.Description, x.Reason ?? "", x.Project?.ProjectName ?? "", x.Discipline?.Name ?? "", x.RelatedDocument?.DocumentNo ?? "", x.RelatedEquipment?.TagNumber ?? "", x.RequestedDate,
            x.TemporaryExpiryDate, x.RiskAssessmentText ?? "", x.RiskAssessedDate, x.ApprovedDate, x.RejectionReason ?? "", x.ImplementationPlan ?? "", x.ImplementedDate, x.DocumentsUpdated, x.UpdatedDocumentsNote ?? "", x.TrainingRequired, x.TrainingCompleted, x.ClosedDate, stage ?? "")];
    }

    [PemsOperation("MocPage", "Attachments")]
    public async Task<List<MocAttachmentRow>> AttachmentsAsync(int id) => await context.DocumentAttachments.AsNoTracking().Where(a => a.MOCId == id && a.IsActive).OrderBy(a => a.UploadDate)
        .Select(a => new MocAttachmentRow(a.AttachmentId, a.FileName, a.FileSize, a.UploadDate)).ToListAsync();

    [PemsOperation("MocPage", "DisciplineChoices")]
    public async Task<List<ReportChoiceRow>> DisciplineChoicesAsync() => (await context.Disciplines.AsNoTracking().Where(x => x.IsActive).Select(x => new { x.DisciplineId, x.Name }).ToListAsync()).Select(x => new ReportChoiceRow(x.DisciplineId.ToString(CultureInfo.InvariantCulture), x.Name)).ToList();

    [PemsOperation("MocPage", "UploadAttachment")]
    public async Task<(bool Success, string? Error)> UploadAttachmentAsync(int? employeeId, int mocId, byte[] file, string? fileName = null)
    {
        if (file is null || file.Length == 0) return (false, Say("فایلی انتخاب نشده.", "No file was chosen."));
        var name = string.IsNullOrWhiteSpace(fileName) ? "attachment.bin" : Path.GetFileName(fileName);
        string key;
        await using (var stream = new MemoryStream(file)) key = await storage.SaveAsync("moc", name, stream);
        await context.DocumentAttachments.AddAsync(new DocumentAttachment
        {
            MOCId = mocId, FileName = name, FileExtension = Path.GetExtension(name), FilePath = key, FileSize = file.Length, MimeType = "application/octet-stream", UploadedById = employeeId, UploadDate = DateTime.Now, IsActive = true, AIStatus = "NotApplicable"
        });
        await context.SaveChangesAsync();
        return (true, null);
    }
}
