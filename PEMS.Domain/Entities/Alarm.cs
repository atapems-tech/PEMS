namespace PEMS.Domain.Entities;

public class Alarm
{
    public int AlarmId { get; set; }

    public int InstrumentId { get; set; }

    public Instrument? Instrument { get; set; }

    public string AlarmTag { get; set; } = string.Empty;

    // نوع آلارم High, Low, HighHigh, LowLow
    public string AlarmType { get; set; } = string.Empty;

    // اولویت Low, Medium, High, Critical
    public string Priority { get; set; } = string.Empty;

    public decimal? SetPoint { get; set; }

    public string? Unit { get; set; }

    public string? Description { get; set; }

    public string? Action { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}