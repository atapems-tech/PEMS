using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class EquipmentTag
{
    [Key]
    public int TagId { get; set; }

    public int EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public string TagNumber { get; set; } = string.Empty;

    // نوع تگ Pump, Valve, Instrument, Motor ...
    public string TagType { get; set; } = string.Empty;

    public string? Area { get; set; }

    public string? Service { get; set; }

    public string? LoopNumber { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}