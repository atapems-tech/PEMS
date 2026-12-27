using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>The class of an equipment (for example "Centrifugal Pump"), the stable base for recommending maintenance: equipment, class, maintenance group,
/// activity. Equipment.EquipmentType stays a free text beside it (the equipment import and older code use it); Equipment.EquipmentClassId is
/// optional.</summary>
public class EquipmentClass : BaseEntity
{
    public int EquipmentClassId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public string? Description { get; set; }

    // ==============================================================================
    // طبق «PEMS Phase 2» بند ۶: طبقه‌بندی سلسله‌مراتبی (مثلاً Rotating Equipment → Pump →
    // Centrifugal Pump) - دقیقاً هم‌الگوی Equipment.ParentEquipmentId موجود (Self-Reference
    // اختیاری، بدون شکستن رکوردهای تخت فاز ۱ که ParentEquipmentClassId=null می‌مانند).
    // ==============================================================================
    public int? ParentEquipmentClassId { get; set; }
    public EquipmentClass? ParentEquipmentClass { get; set; }
    public ICollection<EquipmentClass> ChildEquipmentClasses { get; set; } = new List<EquipmentClass>();

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
