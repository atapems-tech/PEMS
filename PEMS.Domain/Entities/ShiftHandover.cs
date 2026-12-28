using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class ShiftHandover : BaseEntity
{
    public int ShiftHandoverId { get; set; }

    public int OutgoingEmployeeId { get; set; }
    public Employee? OutgoingEmployee { get; set; }

    public int IncomingEmployeeId { get; set; }
    public Employee? IncomingEmployee { get; set; }

    public string? ShiftLabel { get; set; }

    public DateTime HandoverDate { get; set; }

    public string? Notes { get; set; }

    // Draft, Prepared, Acknowledged, Completed
    public string Status { get; set; } = "Draft";

    public DateTime? PreparedDate { get; set; }
    public DateTime? AcknowledgedDate { get; set; }
    public DateTime? CompletedDate { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public List<ShiftHandoverItem> Items { get; set; } = new();
}
