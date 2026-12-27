using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class TenderInvitedVendor : BaseEntity
{
    public int TenderInvitedVendorId { get; set; }

    public int TenderId { get; set; }
    public Tender? Tender { get; set; }

    public int VendorId { get; set; }
    public Vendor? Vendor { get; set; }

    public DateTime InvitedDate { get; set; } = DateTime.Now;

    public bool QualificationConfirmed { get; set; }

    public bool IsActive { get; set; } = true;
}
