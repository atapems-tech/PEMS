using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Equipment : BaseEntity
{
    public int EquipmentId { get; set; }

    public string TagNumber { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    // نوع تجهیز Pump, Motor, Valve, Instrument, Tank ...
    public string EquipmentType { get; set; } = string.Empty;

    public int? EquipmentClassId { get; set; }
    public EquipmentClass? EquipmentClassRef { get; set; }

    // هرگز طبقه‌بندی حدسی ثبت نمی‌شود - این دو فیلد فقط وقتی پر می‌شوند که EquipmentClassId واقعاً تعیین شده باشد (توسط Backfill قاعده‌محور یا کاربر).
    // EXACT/HIGH/MEDIUM/LOW/UNCLASSIFIED و MANUAL/RULE/IMPORT/AI/OEM/LEGACY - طبق قرارداد همین پروژه (رشته‌ی ساده + اعتبارسنجی سمت سرور، نه Enum جدید - مثل
    // PersonnelType بالاتر).
    public string? ClassificationConfidence { get; set; }
    public string? ClassificationSource { get; set; }

    public int ProjectId { get; set; }

    public Project? Project { get; set; }

    public int DisciplineId { get; set; }

    public Discipline? Discipline { get; set; }

    public string? Manufacturer { get; set; }

    public string? Model { get; set; }

    public string? SerialNumber { get; set; }

    // وضعیت تجهیز Active, Spare, Retired
    public string Status { get; set; } = "Active";

    public string? Description { get; set; }

    public string? Area { get; set; }
    public string? PIDNumber { get; set; }

    public int? FunctionalLocationId { get; set; }
    public FunctionalLocation? FunctionalLocationRef { get; set; }

    public int? ParentEquipmentId { get; set; }
    public Equipment? ParentEquipment { get; set; }
    public ICollection<Equipment> ChildEquipments { get; set; } = new List<Equipment>();

    public DateTime? InstallationDate { get; set; }

    public int? RelatedMRId { get; set; }
    public MaterialRequisition? RelatedMR { get; set; }

    public string? MRNumberRaw { get; set; }
    public string? PONumberRaw { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<EngineeringDocument> EngineeringDocuments { get; set; } = new List<EngineeringDocument>();
}