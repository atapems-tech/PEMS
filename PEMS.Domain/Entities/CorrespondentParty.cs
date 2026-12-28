using System.ComponentModel.DataAnnotations;
using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class CorrespondentParty : BaseEntity
{
    public int CorrespondentPartyId { get; set; }

    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(30)]
    public string? Code { get; set; }

    // Client, Consultant, Contractor, Vendor
    [Required, MaxLength(20)]
    public string PartyType { get; set; } = "Vendor";

    public int? VendorId { get; set; }
    public Vendor? Vendor { get; set; }

    public bool IsProvisional { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
