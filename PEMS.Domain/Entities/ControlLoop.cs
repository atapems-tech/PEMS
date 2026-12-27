using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class ControlLoop
{
    [Key]
    public int LoopId { get; set; }

    public string LoopNumber { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? ProcessArea { get; set; }

    public string? ControllerType { get; set; }

    public string? ControllerSystem { get; set; }

    public int? InstrumentId { get; set; }

    public Instrument? Instrument { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}