using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>Found by its name: a changed copy of the model supply.catalogue-part may still keep its description in this class instead of in its table.</summary>
public class PartCatalogueRequestAttribute : BaseEntity
{
    public int RequestAttributeId { get; set; }
    public int PartCatalogueRequestId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Value { get; set; }
    public int SortOrder { get; set; }
}
