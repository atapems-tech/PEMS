using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class KnowledgeBaseEntry : BaseEntity
{
    public int KnowledgeBaseEntryId { get; set; }

    // Document, VDRComment, ProcurementCommunication, DisciplineTask, ...
    public string SourceType { get; set; } = string.Empty;

    public int SourceId { get; set; }

    public string Content { get; set; } = string.Empty;

    public string EmbeddingJson { get; set; } = string.Empty;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public DateTime? UpdatedDate { get; set; }
}
