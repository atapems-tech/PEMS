namespace PEMS.Application.DTOs;

/// <summary>
/// خلاصه‌ی Asset برای نمایش داخل تب Equipment/Details - جزئیات کامل همچنان روی صفحه‌ی
/// اختصاصی Asset/Details می‌ماند، دقیقاً مثل الگوی InstrumentPassportSummaryDto.
/// </summary>
public class AssetSummaryDto
{
    public int AssetId { get; set; }
    public string AssetNumber { get; set; } = "";
    public string? FunctionalLocation { get; set; }
    public string? FunctionalLocationBreadcrumb { get; set; }
    public string? MaintenanceClass { get; set; }
    public DateTime? CommissioningDate { get; set; }
    public string Status { get; set; } = "";
    public string? CriticalityClass { get; set; }
}
