using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Common;

/// <summary>The shared fields: who created and changed a row, RowVersion (two users cannot overwrite each other) and TenantId (kept for several companies;
/// not used yet, null). CreatedDate, ModifiedDate and IsActive are left out on purpose: many entities already have them with slightly different names and
/// meanings.</summary>
public abstract class BaseEntity
{
    public string? CreatedBy { get; set; }

    public string? ModifiedBy { get; set; }

    [Timestamp]
    public byte[]? RowVersion { get; set; }

    public int? TenantId { get; set; }
}
