using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Documents;

// SCRUM-1320 (W1-D, area TechnicalQuery): the TQ / TSR / RFI pages (SCRUM-758) as named queries and a named action of the module documents: the list with its filters and counts, the
// details with the attachments and the running workflow stage, the discipline choices and the attachment upload (saved in the technical-queries store and linked as before). The code
// moved unchanged from TechnicalQueryOperations; none named a permission, as before (the menu and the signed-in user decide). Raise, respond, confirm and reopen stay operations of
// ITechnicalQueryService (its workflow, with the responsible discipline as the actor of each stage).

public sealed record TechnicalQueryRow(int TechnicalQueryId, string QueryNumber, string QueryType, string Subject, string Discipline, string Priority, DateTime? RequiredResponseDate, string Status, bool IsOverdue);
public sealed record TechnicalQueryCountRow(int Total, int Open, int Overdue);
public sealed record TechnicalQueryHeadRow(int TechnicalQueryId, string QueryNumber, string QueryType, string Status, string Subject, string Description, string Project, string Discipline, string RelatedDocument, int? RelatedDocumentId, string RelatedEquipment,
    int? RelatedEquipmentId, string Priority, DateTime RaisedDate, DateTime? RequiredResponseDate, bool IsOverdue, string ResponseText, DateTime? RespondedDate, string WorkflowStage);
public sealed record TechnicalQueryAttachmentRow(int AttachmentId, string FileName, long FileSize, DateTime UploadDate);

public static class TechnicalQueryReads
{
    private static IQueryable<PEMS.Domain.Entities.TechnicalQuery> Filtered(PEMSDbContext context, string? queryType, string? status, int? projectId)
    {
        var query = context.TechnicalQueries.AsNoTracking().Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(queryType)) query = query.Where(x => x.QueryType == queryType);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        if (projectId.HasValue) query = query.Where(x => x.ProjectId == projectId.Value);
        return query;
    }

    public static async Task<List<TechnicalQueryRow>> ListAsync(PEMSDbContext context, string? queryType = null, string? status = null, int? projectId = null)
    {
        var now = DateTime.Now;
        return await Filtered(context, queryType, status, projectId).OrderByDescending(x => x.RaisedDate).ThenByDescending(x => x.TechnicalQueryId).Take(500)
            .Select(x => new TechnicalQueryRow(x.TechnicalQueryId, x.QueryNumber, x.QueryType, x.Subject, x.Discipline != null ? x.Discipline.Name : "", x.Priority, x.RequiredResponseDate, x.Status,
                (x.Status == "Open" || x.Status == "Reopened") && x.RequiredResponseDate.HasValue && x.RequiredResponseDate.Value < now)).ToListAsync();
    }

    public static async Task<List<TechnicalQueryCountRow>> CountsAsync(PEMSDbContext context, string? queryType = null, string? status = null, int? projectId = null)
    {
        var q = Filtered(context, queryType, status, projectId);
        var now = DateTime.Now;
        return [new TechnicalQueryCountRow(await q.CountAsync(), await q.CountAsync(x => x.Status == "Open" || x.Status == "Reopened" || x.Status == "PendingConfirmation"),
            await q.CountAsync(x => (x.Status == "Open" || x.Status == "Reopened") && x.RequiredResponseDate.HasValue && x.RequiredResponseDate.Value < now))];
    }

    public static async Task<List<TechnicalQueryHeadRow>> HeadAsync(PEMSDbContext context, int id)
    {
        var x = await context.TechnicalQueries.AsNoTracking().Include(t => t.Discipline).Include(t => t.Project).Include(t => t.RelatedDocument).Include(t => t.RelatedEquipment).FirstOrDefaultAsync(t => t.TechnicalQueryId == id);
        if (x is null) return [];
        var stage = await context.WorkflowInstances.AsNoTracking().Where(w => w.Module == "TechnicalQuery" && w.BusinessObjectType == "TechnicalQuery" && w.BusinessObjectId == id).OrderByDescending(w => w.StartDate)
            .Select(w => w.Status == "Running" && w.CurrentStage != null ? w.CurrentStage.Name : "").FirstOrDefaultAsync();
        return [new TechnicalQueryHeadRow(x.TechnicalQueryId, x.QueryNumber, x.QueryType, x.Status, x.Subject, x.Description ?? "", x.Project?.ProjectName ?? "", x.Discipline?.Name ?? "", x.RelatedDocument?.DocumentNo ?? "", x.RelatedDocumentId,
            x.RelatedEquipment?.TagNumber ?? "", x.RelatedEquipmentId, x.Priority, x.RaisedDate, x.RequiredResponseDate, x.IsOverdue, x.ResponseText ?? "", x.RespondedDate, stage ?? "")];
    }

    public static async Task<List<TechnicalQueryAttachmentRow>> AttachmentsAsync(PEMSDbContext context, int id) => await context.DocumentAttachments.AsNoTracking().Where(a => a.TechnicalQueryId == id && a.IsActive).OrderBy(a => a.UploadDate)
        .Select(a => new TechnicalQueryAttachmentRow(a.AttachmentId, a.FileName, a.FileSize, a.UploadDate)).ToListAsync();

    public static async Task<List<DocumentChoiceRow>> DisciplineChoicesAsync(PEMSDbContext context) => (await context.Disciplines.AsNoTracking().Where(x => x.IsActive).Select(x => new { x.DisciplineId, x.Name }).ToListAsync())
        .Select(x => new DocumentChoiceRow(x.DisciplineId.ToString(CultureInfo.InvariantCulture), x.Name)).ToList();

    public static async Task<NamedFunctionResult> UploadAttachmentAsync(PEMSDbContext context, IFileStorageService storage, int? employeeId, int technicalQueryId, byte[]? file, string? fileName = null)
    {
        if (file is null || file.Length == 0) return NamedFunctionResult.Refused("No file was chosen.", "فایلی انتخاب نشده.");
        var name = string.IsNullOrWhiteSpace(fileName) ? "attachment.bin" : Path.GetFileName(fileName);
        string key;
        await using (var stream = new MemoryStream(file)) key = await storage.SaveAsync("technical-queries", name, stream);
        await context.DocumentAttachments.AddAsync(new PEMS.Domain.Entities.DocumentAttachment
        {
            TechnicalQueryId = technicalQueryId, FileName = name, FileExtension = Path.GetExtension(name), FilePath = key, FileSize = file.Length, MimeType = "application/octet-stream", UploadedById = employeeId, UploadDate = DateTime.Now, IsActive = true, AIStatus = "NotApplicable"
        });
        await context.SaveChangesAsync();
        return NamedFunctionResult.Done;
    }
}

/// <summary>The queries of the list, newest first (old TechnicalQueryPage.List).</summary>
public sealed class TechnicalQueriesQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.technical-queries";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await TechnicalQueryReads.ListAsync(call.Services.GetRequiredService<PEMSDbContext>(), NamedArgs.Value<string>(call.Args, "queryType"), NamedArgs.Value<string>(call.Args, "status"), NamedArgs.Value<int?>(call.Args, "projectId")));
}

/// <summary>The counts of the list (old TechnicalQueryPage.Counts).</summary>
public sealed class TechnicalQueryCountsQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.technical-query-counts";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await TechnicalQueryReads.CountsAsync(call.Services.GetRequiredService<PEMSDbContext>(), NamedArgs.Value<string>(call.Args, "queryType"), NamedArgs.Value<string>(call.Args, "status"), NamedArgs.Value<int?>(call.Args, "projectId")));
}

/// <summary>The head of one query with its running stage (old TechnicalQueryPage.Head); no id, no row.</summary>
public sealed class TechnicalQueryHeadQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.technical-query-head";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => NamedArgs.Value<int?>(call.Args, "id") is { } id ? DocumentFlowReads.Answer(await TechnicalQueryReads.HeadAsync(call.Services.GetRequiredService<PEMSDbContext>(), id)) : ([], 0);
}

/// <summary>The attachments of one query (old TechnicalQueryPage.Attachments); no id, no row.</summary>
public sealed class TechnicalQueryAttachmentsQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.technical-query-attachments";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => NamedArgs.Value<int?>(call.Args, "id") is { } id ? DocumentFlowReads.Answer(await TechnicalQueryReads.AttachmentsAsync(call.Services.GetRequiredService<PEMSDbContext>(), id)) : ([], 0);
}

/// <summary>The active disciplines as choices (old TechnicalQueryPage.DisciplineChoices).</summary>
public sealed class TechnicalQueryDisciplinesQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.technical-query-disciplines";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await TechnicalQueryReads.DisciplineChoicesAsync(call.Services.GetRequiredService<PEMSDbContext>()));
}

/// <summary>Uploads an attachment of a query (old TechnicalQueryPage.UploadAttachment; the upload guard checks the file with the definition's profile first).</summary>
public sealed class TechnicalQueryUploadAction : NamedCommand
{
    public override string Name => "documents.technical-query-upload";
    protected override string? Right => null;
    public override Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        => TechnicalQueryReads.UploadAttachmentAsync(call.Services.GetRequiredService<PEMSDbContext>(), call.Services.GetRequiredService<IFileStorageService>(),   // no file: "no file was chosen", as before
            NamedArgs.Value<int?>(Texts(call), "employeeId"), NamedArgs.Value<int>(Texts(call), "technicalQueryId"), Files(call).GetValueOrDefault("file")?.Bytes, Texts(call).GetValueOrDefault("fileName"));
}
