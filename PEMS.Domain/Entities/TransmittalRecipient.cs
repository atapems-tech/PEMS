namespace PEMS.Domain.Entities;

public class TransmittalRecipient
{
    public int TransmittalRecipientId { get; set; }

    public int TransmittalId { get; set; }
    public Transmittal? Transmittal { get; set; }

    public string Name { get; set; } = string.Empty;

    // Internal, External, Vendor, Client
    public string RecipientType { get; set; } = "External";

    public string? Organization { get; set; }

    public bool ResponseRequired { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public DateTime? AcknowledgedAt { get; set; }

    public int? AcknowledgedById { get; set; }
    public Employee? AcknowledgedBy { get; set; }

    public string? AcknowledgementNote { get; set; }
}
