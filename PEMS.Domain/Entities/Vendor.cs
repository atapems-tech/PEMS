using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Vendor : BaseEntity
{
    public int VendorId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? VendorCode { get; set; }

    public string? Country { get; set; }

    public string? ContactName { get; set; }

    public string? ContactEmail { get; set; }

    public string? ContactPhone { get; set; }

    // Low / Medium / High - آخرین نتیجه‌ی محاسبه‌ی ریسک AI (کش شده، برای نمایش سریع در لیست‌ها)
    public string RiskLevel { get; set; } = "Unknown";

    public double? RiskScore { get; set; }

    public DateTime? RiskAssessedDate { get; set; }

    public string QualificationStatus { get; set; } = "NotQualified";

    public string? QualificationCategory { get; set; }

    public DateTime? QualificationEffectiveDate { get; set; }

    public DateTime? QualificationExpiryDate { get; set; }

    public string? QualificationEvidenceReference { get; set; }

    public int? QualificationReviewedById { get; set; }
    public Employee? QualificationReviewedBy { get; set; }

    public string? QualificationNotes { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<Contract> Contracts { get; set; } = new List<Contract>();

    public ICollection<EngineeringDocument> EngineeringDocuments { get; set; } = new List<EngineeringDocument>();
}
