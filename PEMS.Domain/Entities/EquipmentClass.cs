using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class EquipmentClass : BaseEntity
{
    public int EquipmentClassId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public string? Description { get; set; }

    public int? ParentEquipmentClassId { get; set; }
    public EquipmentClass? ParentEquipmentClass { get; set; }
    public ICollection<EquipmentClass> ChildEquipmentClasses { get; set; } = new List<EquipmentClass>();

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
