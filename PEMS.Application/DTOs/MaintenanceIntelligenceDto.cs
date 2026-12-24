namespace PEMS.Application.DTOs;

/// <summary>
/// طبق بند ۱۵: قاعده‌ی تشخیص - همان تجهیز + همان حالت‌خرابی (یا نام رشته‌ای وقتی FailureModeId
/// موجود نیست)، با حداقل یک زوج خرابی که فاصله‌شان ≤ WindowDays باشد. این قاعده صریح و
/// پیکربندی‌پذیر است (پارامتر windowDays) - نه یک تعریف پنهان.
/// </summary>
public class RepeatFailureGroupDto
{
    public int EquipmentId { get; set; }
    public string TagNumber { get; set; } = string.Empty;
    public string FailureModeKey { get; set; } = string.Empty;
    public int OccurrenceCount { get; set; }
    public DateTime FirstOccurrence { get; set; }
    public DateTime LastOccurrence { get; set; }
    public int WindowDays { get; set; }
    public List<DateTime> OccurrenceDates { get; set; } = new();
}

/// <summary>Per criticality class: its active equipment, and how many of it an active maintenance strategy covers.</summary>
public class CriticalityFailureMaintenanceRowDto
{
    public string CriticalityClass { get; set; } = string.Empty;
    public int EquipmentCount { get; set; }
    public int StrategyCoveredEquipmentCount { get; set; }
}
