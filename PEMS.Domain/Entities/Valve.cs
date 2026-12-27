namespace PEMS.Domain.Entities;

public class Valve
{
    public int ValveId { get; set; }

    public string TagNumber { get; set; } = string.Empty;

    // نوع شیر Ball, Gate, Globe, Butterfly, Control
    public string ValveType { get; set; } = string.Empty;

    public string? Size { get; set; }

    public string? Rating { get; set; }

    public string? Material { get; set; }

    // نوع اکچویتور Manual, Pneumatic, Electric, Hydraulic
    public string? ActuatorType { get; set; }

    public string? FailPosition { get; set; }

    public string? LineNumber { get; set; }

    public string? Manufacturer { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}