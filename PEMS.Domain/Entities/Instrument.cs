namespace PEMS.Domain.Entities;

public class Instrument
{
    public int InstrumentId { get; set; }

    public int EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public string InstrumentType { get; set; } = string.Empty;

    public decimal? RangeMin { get; set; }

    public decimal? RangeMax { get; set; }

    public string? Unit { get; set; }

    public string? SignalType { get; set; }

    public int? CalibrationInterval { get; set; }

    public string? LoopNumber { get; set; }

    public string? System { get; set; }

    public string? SignalClass { get; set; }

    // متغیر فرآیندی اندازه‌گیری‌شده (Pressure, Level, Flow, Temperature ...)
    public string? ProcessVariable { get; set; }

    public string? Accuracy { get; set; }

    // سیگنال خروجی - 4-20mA, HART, Fieldbus, Digital ...
    public string? OutputSignal { get; set; }

    public string? PowerSupply { get; set; }

    public string? Communication { get; set; }

    public string? IPRating { get; set; }

    public string? ProcessConnection { get; set; }

    public string? ElectricalConnection { get; set; }

    public string? HazardousArea { get; set; }

    // نوع حفاظت اکس‌پروف - Exd, Exia, Exe ...
    public string? ExProtection { get; set; }

    public string? Zone { get; set; }

    public string? GasGroup { get; set; }

    public string? TempClass { get; set; }

    public string? FailAction { get; set; }

    public decimal? AlarmSetpoint { get; set; }

    public decimal? TripSetpoint { get; set; }

    public string? SIL { get; set; }

    public string? JunctionBox { get; set; }

    public string? MarshallingCabinet { get; set; }

    public string? CableNumber { get; set; }

    public string? BarrierRelay { get; set; }

    public string? IOCardChannel { get; set; }

    public string? SystemCabinet { get; set; }

    public DateTime? LastCalibrationDate { get; set; }

    public DateTime? NextCalibrationDue { get; set; }

    public DateTime? LastMaintenanceDate { get; set; }

    public DateTime? NextMaintenanceDue { get; set; }

    // وضعیت فعلی - InService, OutOfService, UnderCalibration, UnderMaintenance, Decommissioned
    public string CurrentStatus { get; set; } = "InService";

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}