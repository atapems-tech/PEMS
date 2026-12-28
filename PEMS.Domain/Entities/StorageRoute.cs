using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>Which module and document type an administrator means for which <see cref="StorageProvider"/>. Kept only: uploads do not use it.</summary>
public class StorageRoute : BaseEntity
{
    public int StorageRouteId { get; set; }

    public string Module { get; set; } = string.Empty;

    public string? DocumentType { get; set; }

    public int StorageProviderId { get; set; }
    public StorageProvider? StorageProvider { get; set; }

    public string? RelativeRootPath { get; set; }

    public bool IsEnabled { get; set; } = true;

    public bool IsDefault { get; set; }

    public int Priority { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
