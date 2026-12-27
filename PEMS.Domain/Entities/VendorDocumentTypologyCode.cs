namespace PEMS.Domain.Entities;

public class VendorDocumentTypologyCode
{
    public int VendorDocumentTypologyCodeId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; }
}
