using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Tender : BaseEntity
{
    public int TenderId { get; set; }

    public string TenderNumber { get; set; } = string.Empty;

    public int ProcurementPackageId { get; set; }
    public ProcurementPackage? ProcurementPackage { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime? IssueDate { get; set; }

    public DateTime? ResponseDeadline { get; set; }

    public bool RequiresVendorQualification { get; set; } = true;

    public string? TechnicalRequirements { get; set; }
    public string? CommercialRequirements { get; set; }
    public string? InspectionRequirements { get; set; }
    public string? ContractualRequirements { get; set; }

    // Draft, Issued, Open, Closed, Cancelled, Awarded
    public string Status { get; set; } = "Draft";

    public int? AwardedBidId { get; set; }
    public Bid? AwardedBid { get; set; }

    public DateTime? AwardedDate { get; set; }

    public int? AwardedById { get; set; }
    public Employee? AwardedBy { get; set; }

    public int? ContractId { get; set; }
    public Contract? Contract { get; set; }

    public bool IsActive { get; set; } = true;

    public ICollection<TenderInvitedVendor> InvitedVendors { get; set; } = new List<TenderInvitedVendor>();
    public ICollection<Bid> Bids { get; set; } = new List<Bid>();
}
