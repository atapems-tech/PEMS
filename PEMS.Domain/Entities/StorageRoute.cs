using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>Which module and document type is stored at which StorageProvider. The order (IStorageRouteResolver): an active route of the module and
/// document type; the active default route of the module
/// (DocumentType = null, IsDefault); the enabled default provider. With none of them the error StorageConfigurationInvalid is raised, never a guess.</summary>
public class StorageRoute : BaseEntity
{
    public int StorageRouteId { get; set; }

    // مثلاً "EngineeringDocuments", "VDR", "Contracts", "MaterialRequisition", "Equipment", "AIKnowledgeBase"
    public string Module { get; set; } = string.Empty;

    // اختیاری - قانون دقیق‌تر برای یک زیرمجموعه‌ی خاص از همان Module
    public string? DocumentType { get; set; }

    public int StorageProviderId { get; set; }
    public StorageProvider? StorageProvider { get; set; }

    // زیرپوشه‌ی نسبی اختیاری داخل RootPath همان Provider - برای جداسازی بیشتر در یک Provider مشترک
    public string? RelativeRootPath { get; set; }

    public bool IsEnabled { get; set; } = true;

    // true یعنی این Route قانون پیش‌فرض همان Module است (وقتی DocumentType مشخصی نیامده)
    public bool IsDefault { get; set; }

    // در تشخیص تناقض/اولویت بین چند Route هم‌پوشان استفاده می‌شود - عدد بزرگ‌تر اولویت بالاتر
    public int Priority { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
