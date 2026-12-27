using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PEMS.Domain.Entities;

/// <summary>A formal package of engineering documents sent to a receiver. Once it is no longer Draft, its number, date, documents, receivers and purpose
/// cannot be edited: it is cancelled and issued again as a new record, and the old one keeps its history. RowVersion stops two users from saving over each
/// other.</summary>
public class Transmittal
{
    public int TransmittalId { get; set; }

    public string TransmittalNo { get; set; } = string.Empty;

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    public string From { get; set; } = string.Empty;

    public string To { get; set; } = string.Empty;

    // For Approval / For Construction / For Information / For Review / IFA / IFR / IFI / FI
    public string Purpose { get; set; } = "For Information";

    public string? Description { get; set; }

    // Draft / Sent / Acknowledged / Cancelled
    public string Status { get; set; } = "Draft";

    public DateTime TransmittalDate { get; set; } = DateTime.Now;

    public DateTime? SentDate { get; set; }

    public int? SentById { get; set; }
    public Employee? SentBy { get; set; }

    public bool ResponseRequired { get; set; }

    public DateTime? ResponseDueDate { get; set; }

    public DateTime? ResponseReceivedDate { get; set; }

    public string? ResponseNote { get; set; }

    public DateTime? CancelledDate { get; set; }
    public string? CancelledReason { get; set; }
    public int? CancelledById { get; set; }
    public Employee? CancelledBy { get; set; }

    public int? SupersedesTransmittalId { get; set; }
    public Transmittal? SupersedesTransmittal { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    [Timestamp]
    public byte[]? RowVersion { get; set; }

    public ICollection<TransmittalItem> Items { get; set; } = new List<TransmittalItem>();

    public ICollection<TransmittalRecipient> Recipients { get; set; } = new List<TransmittalRecipient>();

    [NotMapped]
    public bool IsIssued => Status is "Sent" or "Acknowledged";

    [NotMapped]
    public bool IsResponseOverdue =>
        ResponseRequired && ResponseDueDate.HasValue && ResponseReceivedDate == null && DateTime.Now > ResponseDueDate.Value;
}
