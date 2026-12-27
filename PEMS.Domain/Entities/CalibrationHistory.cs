namespace PEMS.Domain.Entities;

/// <summary>تاریخچه‌ی کالیبراسیون ابزار دقیق - طبق «Instrument Equipment Passport»: این جدول Append-only است (هرگز رکورد قدیمی Overwrite/حذف نمی‌شود)، دقیقاً
/// مثل MaintenanceHistory.</summary>
public class CalibrationHistory
{
    public int CalibrationHistoryId { get; set; }

    public int InstrumentId { get; set; }

    public Instrument? Instrument { get; set; }

    public DateTime CalibrationDate { get; set; }

    // نوع کالیبراسیون - Routine, PostRepair, PreCommissioning ...
    public string CalibrationType { get; set; } = "Routine";

    public string? StandardReference { get; set; }

    public string? RangeUnit { get; set; }

    public string? AsFound { get; set; }

    public string? AsLeft { get; set; }

    // نتیجه - Pass, Fail, Adjusted
    public string Result { get; set; } = "Pass";

    public int? TechnicianEmployeeId { get; set; }

    public Employee? Technician { get; set; }

    public string? CertificateNo { get; set; }

    public DateTime? NextDue { get; set; }

    public string? Remarks { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
