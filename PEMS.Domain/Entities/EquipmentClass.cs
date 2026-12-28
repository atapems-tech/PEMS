using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class EquipmentClass : MasterListEntity
{
    public int EquipmentClassId { get; set; }

    public int? ParentEquipmentClassId { get; set; }
    public EquipmentClass? ParentEquipmentClass { get; set; }
    public ICollection<EquipmentClass> ChildEquipmentClasses { get; set; } = new List<EquipmentClass>();
}
