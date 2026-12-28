using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

/// <summary>What the product last wrote into one row of a lookup table it ships (reference-data definition). <c>ShippedHash</c> is the fingerprint of the
/// values the product wrote, so a later update can tell an untouched row (updated by us) from one the customer edited (never overwritten, reported). A lookup
/// row without a state row was not written by the product: it belongs to the customer.</summary>
public class ReferenceDataRowState
{
    public int ReferenceDataRowStateId { get; set; }

    [MaxLength(80)]
    public string ListKey { get; set; } = string.Empty;

    [MaxLength(80)]
    public string RowKey { get; set; } = string.Empty;

    [MaxLength(20)]
    public string Owner { get; set; } = "platform";

    [MaxLength(32)]
    public string ShippedHash { get; set; } = string.Empty;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
