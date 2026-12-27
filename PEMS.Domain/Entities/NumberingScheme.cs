using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class NumberingScheme : BaseEntity
{
    public int NumberingSchemeId { get; set; }

    public string DocumentType { get; set; } = string.Empty;

    public string Pattern { get; set; } = string.Empty;

    public int PadWidth { get; set; } = 4;

    public string Calendar { get; set; } = NumberingCalendars.Jalali;

    public string ResetPeriod { get; set; } = NumberingResetPeriods.Yearly;

    public bool IsActive { get; set; } = true;

    public bool AllowManualEntry { get; set; }

    public int Version { get; set; } = 1;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public DateTime? ModifiedDate { get; set; }
}

public static class NumberingCalendars
{
    public const string Jalali = "Jalali";
    public const string Gregorian = "Gregorian";
    public static readonly IReadOnlyList<string> All = new[] { Jalali, Gregorian };
}

public static class NumberingResetPeriods
{
    public const string Never = "Never";
    public const string Yearly = "Yearly";
    public static readonly IReadOnlyList<string> All = new[] { Never, Yearly };
}
