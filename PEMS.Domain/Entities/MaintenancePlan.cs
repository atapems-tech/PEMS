using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>برنامه‌ی نگهداری فقط نباید تقویمی (هر X روز) باشد - خیلی از تجهیزات دوار (پمپ، کمپرسور، موتور) باید بر اساس ساعت کارکرد یا تعداد سیکل سرویس بشن،
/// نه تاریخ تقویمی.</summary>
public class MaintenancePlan : BaseEntity
{
    public int MaintenancePlanId { get; set; }

    public int EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public int MaintenanceStrategyId { get; set; }

    public MaintenanceStrategy? MaintenanceStrategy { get; set; }

    public int? MaintenanceStrategyAssignmentId { get; set; }
    public MaintenanceStrategyAssignment? MaintenanceStrategyAssignment { get; set; }

    public string ScheduleMode { get; set; } = "Fixed";

    public DateTime? LastCompletionDate { get; set; }

    public string PlanNumber { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public int? JobPlanId { get; set; }
    public JobPlan? JobPlan { get; set; }

    public int? IntervalDays { get; set; }

    // Calendar, Meter, Both
    public string TriggerType { get; set; } = "Calendar";

    // RunningHours, Cycles, ProductionUnits, ...
    public string? MeterType { get; set; }

    public decimal? MeterInterval { get; set; }

    public decimal? LastExecutionMeterReading { get; set; }

    public decimal? NextDueMeterReading { get; set; }

    public DateTime? LastExecutionDate { get; set; }

    public DateTime? NextDueDate { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}