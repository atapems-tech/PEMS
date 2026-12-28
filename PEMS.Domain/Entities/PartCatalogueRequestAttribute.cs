using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class PartCatalogueRequestAttribute : BaseEntity
{
    public int RequestAttributeId { get; set; }
    public int PartCatalogueRequestId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Value { get; set; }
    public int SortOrder { get; set; }
}
