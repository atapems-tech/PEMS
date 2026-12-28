using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class MaintenanceActivity : MasterListEntity
{
    public int MaintenanceActivityId { get; set; }

    public int MaintenanceGroupId { get; set; }
    public MaintenanceGroup? MaintenanceGroup { get; set; }

    public int? MaintenanceTypeId { get; set; }
    public MaintenanceType? MaintenanceType { get; set; }

    public ICollection<MaintenanceActivityEquipmentClass> ApplicableEquipmentClasses { get; set; } = new List<MaintenanceActivityEquipmentClass>();
    public ICollection<MaintenanceActivityStrategyType> ApplicableStrategyTypes { get; set; } = new List<MaintenanceActivityStrategyType>();
    public ICollection<MaintenanceActivityStandardReference> ApplicableStandardReferences { get; set; } = new List<MaintenanceActivityStandardReference>();
}

public class MaintenanceActivityEquipmentClass
{
    public int MaintenanceActivityId { get; set; }
    public MaintenanceActivity? MaintenanceActivity { get; set; }

    public int EquipmentClassId { get; set; }
    public EquipmentClass? EquipmentClass { get; set; }
}

public class MaintenanceActivityStrategyType
{
    public int MaintenanceActivityId { get; set; }
    public MaintenanceActivity? MaintenanceActivity { get; set; }

    public int MaintenanceStrategyTypeId { get; set; }
    public MaintenanceStrategyType? MaintenanceStrategyType { get; set; }
}

public class MaintenanceActivityStandardReference
{
    public int MaintenanceActivityId { get; set; }
    public MaintenanceActivity? MaintenanceActivity { get; set; }

    public int StandardReferenceId { get; set; }
    public StandardReference? StandardReference { get; set; }
}
