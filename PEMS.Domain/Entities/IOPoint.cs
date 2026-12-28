namespace PEMS.Domain.Entities;

public class IOPoint
{
    public int IOPointId { get; set; }

    public int InstrumentId { get; set; }

    public Instrument? Instrument { get; set; }

    public string TagNumber { get; set; } = string.Empty;

    public string IOType { get; set; } = string.Empty;

    public string? SignalType { get; set; }

    public string? PLCName { get; set; }

    public string? Rack { get; set; }

    public string? Slot { get; set; }

    public string? Channel { get; set; }

    public string? Address { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}