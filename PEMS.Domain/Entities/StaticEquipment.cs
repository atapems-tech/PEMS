namespace PEMS.Domain.Entities;

public class StaticEquipment
{
    public int StaticEquipmentId { get; set; }

    public int MechanicalEquipmentId { get; set; }

    public MechanicalEquipment? MechanicalEquipment { get; set; }

    // نوع تجهیز Vessel, Tank, Column, Heat Exchanger, Filter
    public string EquipmentType { get; set; } = string.Empty;

    public decimal? Volume { get; set; }

    public decimal? DesignPressure { get; set; }

    public decimal? DesignTemperature { get; set; }

    public string? Material { get; set; }

    public string? Orientation { get; set; }

    public string? CodeStandard { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}