namespace PEMS.Domain.Entities;

public class DocumentTypeCode
{
    public int DocumentTypeCodeId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? ImportAliases { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; }
}
