namespace PEMS.Application.Imports;

/// <summary>One row of an import preview: its row number in the workbook, what it names, accepted or not, and its messages (errors or warnings, translated).</summary>
public sealed record ImportPreviewRow(int RowNumber, string Reference, bool Accepted, string Status, string Messages);

/// <summary>What one run of an import kind gives back: the counts, whether it was written, whether a commit is allowed, an optional detail line and the rows.
/// <see cref="Raw"/> is the kind's own result (kept for its error report).</summary>
public sealed record ImportPreviewOutcome(int RowsRead, int RowsAccepted, int RowsRejected, bool Committed, bool CanCommit, string Detail, IReadOnlyList<ImportPreviewRow> Rows, object? Raw = null);

/// <summary>The head of a kept preview (the page shows it as KPI tiles).</summary>
public sealed record ImportPreviewSummaryRow(string Token, string Kind, string Stage, int RowsRead, int RowsAccepted, int RowsRejected, bool Committed, bool CanCommit, bool HasRejected, string Detail);

/// <summary>A step answer: Success false = Error is the refusal (a resource key with Args, or text); NewId is the token of the kept result, {result} in the redirect.</summary>
public sealed record ImportPreviewStepResult(bool Success, string? Error, string? NewId = null, object?[]? Args = null);

/// <summary>A file answer (the error report); Success false is a refusal.</summary>
public sealed record ImportPreviewFileResult(bool Success, string? Error, byte[]? Bytes = null, string? FileName = null, string? ContentType = null);

/// <summary>
/// One import that can be previewed (SCRUM-948): a kind name ("strategies", "assignments", "organization"), its own permission check and its run.
/// RunAsync with commit false only validates; with commit true it writes. A new import joins the preview by registering one more kind, never by a new page.
/// </summary>
public interface IImportPreviewKind
{
    string Kind { get; }
    Task<bool> CanUseAsync();
    Task<ImportPreviewOutcome> RunAsync(byte[] file, bool commit);
    /// <summary>The downloadable report of the rejected rows, or null when the kind has none.</summary>
    byte[]? ErrorReport(ImportPreviewOutcome outcome) => null;
}
