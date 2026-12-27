namespace PEMS.Domain.Entities;

public class MechanicalEquipment
{
    public int MechanicalEquipmentId { get; set; }

    public int? EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public string TagNumber { get; set; } = string.Empty;

    // نوع تجهیز Pump, Compressor, Vessel, Tank, Heat Exchanger
    public string EquipmentType { get; set; } = string.Empty;

    public decimal? DesignPressure { get; set; }

    public decimal? DesignTemperature { get; set; }

    public decimal? OperatingPressure { get; set; }

    public decimal? OperatingTemperature { get; set; }

    public string? Material { get; set; }

    public string? Manufacturer { get; set; }

    public string? Model { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}