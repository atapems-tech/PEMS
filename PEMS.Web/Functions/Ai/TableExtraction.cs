using Microsoft.EntityFrameworkCore;
using PEMS.Application.AI.Models;
using PEMS.Application.AI.Parser;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Ai;

/// <summary>
/// SCRUM-1340 (W5-D): in the named-function home of the module ai: the operations of the area TableExtraction, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-753: the review commands of the table extraction pages over the import service (the texts of the controller are kept).
/// Contract: SCRUM-753: the review commands of the table extraction pages (same rules and texts as TableExtractionController). A failure of the service is a refusal with its message.
/// </summary>
public sealed class TableExtractionFunctions(PEMSDbContext context, ITableExtractionImportService import)
{
    // attachment.FilePath is a web path (/uploads/intake/x.pdf), not a disk path
    private static string PhysicalPath(DocumentAttachment attachment) => Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", attachment.FilePath.TrimStart('/', '\\'));

    private static TableExtractionRowInput ToInput(ExtractedTableRow r) => new()
    {
        TagNumber = r.TagNumber, Description = r.Description, JunctionBox = r.JunctionBox, Terminal = r.Terminal, CableNo = r.CableNo, MarshallingCabinet = r.MarshallingCabinet, MarshallingTerminal = r.MarshallingTerminal,
        SystemCabinet = r.SystemCabinet, IoCard = r.IoCard, IoChannel = r.IoChannel, IoAddress = r.IoAddress, DcsTagNo = r.DcsTagNo, LoopNo = r.LoopNo, System = r.System, SignalClass = r.SignalClass,
        SpareOrHotSpare = r.SpareOrHotSpare, Remarks = r.Remarks, RawExtra = r.RawExtra
    };

    /// <summary>Extracts the table again (without AI) and stages it as a batch to review; answers the id of the new batch.</summary>
    [PEMS.Application.Common.PemsOperation("TableExtraction", "StageForReview", "TableExtraction.Create")]
    public async Task<int> StageForReviewAsync(int attachmentId, int? employeeId)
    {
        var attachment = await context.DocumentAttachments.FirstOrDefaultAsync(x => x.AttachmentId == attachmentId) ?? throw new InvalidOperationException("The file was not found.");
        if (!DeterministicTableExtractor.CanHandle(attachment.FileExtension)) throw new InvalidOperationException($"Stage کردن فقط برای PDF پشتیبانی می‌شود (فایل فعلی: {attachment.FileExtension}).");
        var path = PhysicalPath(attachment);
        if (!File.Exists(path)) throw new InvalidOperationException($"فایل روی دیسک یافت نشد: {path}");
        try
        {
            var tableData = await Task.Run(() => DeterministicTableExtractor.Extract(path));
            return await import.StageAsync(attachmentId, "Deterministic", tableData.Rows.Select(ToInput).ToList(), employeeId);
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException($"خطا در استخراج/Stage: {ex.Message}", ex);
        }
    }
}
