using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Documents;

// SCRUM-1320 (W1-D, area DocumentFlow): the reads of the revision history and of the document approval queue, as named queries of the module documents. The code moved unchanged from
// DocumentFlowOperations (SCRUM-684, 686): same filters, same order, same limits; the reads named no permission.

public sealed record DocumentRevisionRow(int RevisionId, int DocumentId, string DocumentNo, string RevisionNo, string PreviousRevisionNo, string Status, string IssuePurpose, DateTime RevisionDate, string PreparedBy, string CheckedBy, string ApprovedBy);

public sealed record PendingDocumentRow(int DocumentId, string DocumentNo, string Title, string Project, string Discipline, string Status, string RevisionNo);

public sealed record WorkflowHistoryRow(int WorkflowId, string DocumentNo, string Action, string FromStatus, string ToStatus, string ActionBy, DateTime ActionDate, string Comment);

/// <summary>A choice of a filter: its value and its label.</summary>
public sealed record DocumentChoiceRow(string Value, string Label);

/// <summary>The reads of the three document screens over the context (the bodies of the old operations).</summary>
public static class DocumentFlowReads
{
    private static string Name(string? first, string? last) => ((first ?? "") + " " + (last ?? "")).Trim();

    public static async Task<List<DocumentRevisionRow>> RevisionsAsync(PEMSDbContext context, int? documentId = null)
    {
        var query = context.DocumentRevisions.AsNoTracking().Where(x => x.IsActive);
        if (documentId.HasValue) query = query.Where(x => x.DocumentId == documentId.Value);
        var rows = await query.OrderByDescending(x => x.RevisionDate).ThenByDescending(x => x.RevisionId).Take(2000)
            .Select(x => new
            {
                x.RevisionId, x.DocumentId, DocumentNo = x.Document != null ? x.Document.DocumentNo : null, x.RevisionNo, x.PreviousRevisionNo, x.Status, x.IssuePurpose, x.RevisionDate,
                Prepared = x.PreparedBy != null ? x.PreparedBy.FirstName + " " + x.PreparedBy.LastName : "",
                Checked = x.CheckedBy != null ? x.CheckedBy.FirstName + " " + x.CheckedBy.LastName : "",
                Approved = x.ApprovedBy != null ? x.ApprovedBy.FirstName + " " + x.ApprovedBy.LastName : ""
            }).ToListAsync();
        return rows.Select(x => new DocumentRevisionRow(x.RevisionId, x.DocumentId, x.DocumentNo ?? "", x.RevisionNo ?? "", x.PreviousRevisionNo ?? "", x.Status ?? "", x.IssuePurpose ?? "", x.RevisionDate, x.Prepared, x.Checked, x.Approved)).ToList();
    }

    public static async Task<List<DocumentChoiceRow>> DocumentChoicesAsync(PEMSDbContext context)
        => (await context.EngineeringDocuments.AsNoTracking().OrderBy(x => x.DocumentNo).Select(x => new { x.DocumentId, x.DocumentNo, x.Title }).ToListAsync())
            .Select(x => new DocumentChoiceRow(x.DocumentId.ToString(CultureInfo.InvariantCulture), x.DocumentNo + " - " + x.Title)).ToList();

    public static async Task<List<PendingDocumentRow>> PendingAsync(PEMSDbContext context, string? status = null)
    {
        var query = context.EngineeringDocuments.AsNoTracking().Where(x => x.IsActive);
        // without a filter both waiting stages show: Submitted (waits for the check) and Checked (waits for the approval)
        query = string.IsNullOrWhiteSpace(status) ? query.Where(x => x.Status == "Submitted" || x.Status == "Checked") : query.Where(x => x.Status == status);
        var rows = await query.OrderBy(x => x.ModifiedDate ?? x.CreatedDate).ThenBy(x => x.DocumentId).Take(2000)
            .Select(x => new { x.DocumentId, x.DocumentNo, x.Title, Project = x.Project != null ? x.Project.ProjectName : null, Discipline = x.Discipline != null ? x.Discipline.Name : null, x.Status, x.RevisionNo }).ToListAsync();
        return rows.Select(x => new PendingDocumentRow(x.DocumentId, x.DocumentNo ?? "", x.Title ?? "", x.Project ?? "", x.Discipline ?? "", x.Status ?? "", x.RevisionNo ?? "")).ToList();
    }

    public static async Task<List<WorkflowHistoryRow>> HistoryAsync(PEMSDbContext context)
    {
        var rows = await context.DocumentWorkflows.AsNoTracking().OrderByDescending(x => x.ActionDate).Take(30)
            .Select(x => new { x.WorkflowId, DocumentNo = x.Document != null ? x.Document.DocumentNo : null, x.ActionType, x.FromStatus, x.ToStatus, First = x.ActionBy != null ? x.ActionBy.FirstName : null, Last = x.ActionBy != null ? x.ActionBy.LastName : null, x.ActionDate, x.Comment }).ToListAsync();
        return rows.Select(x => new WorkflowHistoryRow(x.WorkflowId, x.DocumentNo ?? "", x.ActionType ?? "", x.FromStatus ?? "", x.ToStatus ?? "", x.First is null ? "—" : Name(x.First, x.Last), x.ActionDate, x.Comment ?? "")).ToList();
    }

    /// <summary>The answer of a query: its rows and their count.</summary>
    public static (IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total) Answer(object answer)
    {
        var rows = NamedRows.Rows(answer);
        return (rows, rows.Count);
    }
}

/// <summary>The revisions of the documents, newest first (old DocumentRevisionPage.List; no permission of its own).</summary>
public sealed class DocumentRevisionsQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.revisions";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await DocumentFlowReads.RevisionsAsync(call.Services.GetRequiredService<PEMSDbContext>(), NamedArgs.Value<int?>(call.Args, "documentId")));
}

/// <summary>The documents to filter the revisions by (old DocumentRevisionPage.DocumentChoices; no permission of its own).</summary>
public sealed class DocumentRevisionDocumentsQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.revision-documents";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await DocumentFlowReads.DocumentChoicesAsync(call.Services.GetRequiredService<PEMSDbContext>()));
}

/// <summary>The documents waiting for a check or an approval (old DocumentWorkflowPage.Pending; no permission of its own).</summary>
public sealed class DocumentPendingQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.pending";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await DocumentFlowReads.PendingAsync(call.Services.GetRequiredService<PEMSDbContext>(), NamedArgs.Value<string>(call.Args, "status")));
}

/// <summary>The last thirty steps of the document workflow (old DocumentWorkflowPage.History; no permission of its own).</summary>
public sealed class DocumentWorkflowHistoryQuery : INamedQuery, ICodePermission
{
    public string Name => "documents.workflow-history";
    public string? Permission(IReadOnlyDictionary<string, object?> input) => null;
    public async Task<(IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int Total)> RunAsync(NamedQueryCall call, CancellationToken ct)
        => DocumentFlowReads.Answer(await DocumentFlowReads.HistoryAsync(call.Services.GetRequiredService<PEMSDbContext>()));
}
