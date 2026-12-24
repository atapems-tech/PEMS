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
