namespace PEMS.Application.DTOs;

/// <summary>هویت تجهیز که همه‌جا (فرم، لیست، Plan، WO) یکسان و فقط‌خواندنی نمایش داده می‌شود.</summary>
public class EquipmentIdentityDto
{
    public int EquipmentId { get; set; }
    public string Tag { get; set; } = "";
    public string Name { get; set; } = "";
    public int? EquipmentClassId { get; set; }
    public string? EquipmentClassName { get; set; }
    public string? EquipmentClassCode { get; set; }
    public string? Area { get; set; }
    public string? Unit { get; set; }
    public string? CriticalityClass { get; set; }
}

// ==================== Coverage ====================

public class CoverageRowDto
{
    public string Key { get; set; } = "";
    public int TotalEquipment { get; set; }
    public int WithApprovedStrategy { get; set; }
    public int WithoutStrategy { get; set; }
    public double CoveragePercent => TotalEquipment == 0 ? 0 : Math.Round(100.0 * WithApprovedStrategy / TotalEquipment, 1);
}

public class UncoveredCriticalRowDto
{
    public EquipmentIdentityDto Equipment { get; set; } = new();
}

public class StrategyCoverageDto
{
    public int TotalEquipment { get; set; }
    public int CoveredEquipment { get; set; }
    public List<CoverageRowDto> ByCriticality { get; set; } = new();
    public List<CoverageRowDto> ByClass { get; set; } = new();
    public List<UncoveredCriticalRowDto> CriticalWithoutStrategy { get; set; } = new();
    public int CriticalWithoutStrategyTotal { get; set; }
    public int UnratedEquipment { get; set; }
    public int UnclassifiedEquipment { get; set; }
}
