using System.ComponentModel.DataAnnotations;
using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>Links a version of a strategy, defined on an equipment class, to a tag; a maintenance plan is made from this assignment, not from a free pair
/// of equipment and strategy. A tag has one active assignment per template. A tag may override the interval, the work text or the justification, but only
/// after an approval by someone other than the requester (OverrideStatus = Approved).</summary>
public class MaintenanceStrategyAssignment : BaseEntity
{
    public int MaintenanceStrategyAssignmentId { get; set; }

    public int MaintenanceStrategyId { get; set; }
    public MaintenanceStrategy? MaintenanceStrategy { get; set; }

    public int EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    // Active, Suspended, Retired
    public string Status { get; set; } = "Active";

    public DateTime AssignedDate { get; set; } = DateTime.Now;

    public int? AssignedByEmployeeId { get; set; }

    // ==================== Override مستند سطح تگ ====================
    public int? OverrideIntervalDays { get; set; }

    [MaxLength(1000)]
    public string? OverrideTaskNote { get; set; }

    [MaxLength(1000)]
    public string? OverrideJustification { get; set; }

    // None, Pending, Approved, Rejected
    public string OverrideStatus { get; set; } = "None";

    public int? OverrideRequestedByEmployeeId { get; set; }
    public int? OverrideApprovedByEmployeeId { get; set; }
    public DateTime? OverrideApprovedAt { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
