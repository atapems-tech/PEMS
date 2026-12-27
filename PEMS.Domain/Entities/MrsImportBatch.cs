namespace PEMS.Domain.Entities;

public class MrsImportBatch
{
    public int MrsImportBatchId { get; set; }

    public string SourceFileName { get; set; } = string.Empty;

    public string? SourceSheet { get; set; }

    public int? ImportedById { get; set; }
    public Employee? ImportedBy { get; set; }

    public DateTime ImportDate { get; set; } = DateTime.Now;

    public int? SourceAttachmentId { get; set; }
    public DocumentAttachment? SourceAttachment { get; set; }

    public int TotalRows { get; set; }

    // Staged, InReview, Committed, Cancelled
    public string Status { get; set; } = "Staged";

    public ICollection<MrsImportRow> Rows { get; set; } = new List<MrsImportRow>();
}
