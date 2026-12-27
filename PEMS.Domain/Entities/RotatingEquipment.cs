namespace PEMS.Domain.Entities;

public class RotatingEquipment
{
    public int RotatingEquipmentId { get; set; }

    public int MechanicalEquipmentId { get; set; }

    public MechanicalEquipment? MechanicalEquipment { get; set; }

    // نوع تجهیز Pump, Compressor, Fan, Blower
    public string EquipmentType { get; set; } = string.Empty;

    public decimal? FlowRate { get; set; }

    public decimal? Head { get; set; }

    public int? SpeedRPM { get; set; }

    public decimal? PowerKW { get; set; }

    // نوع درایور Motor, Turbine, Engine
    public string? DriverType { get; set; }

    public string? BearingType { get; set; }

    public string? LubricationType { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}