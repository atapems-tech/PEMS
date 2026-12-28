using System.ComponentModel.DataAnnotations;
using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class WorkOrder : BaseEntity
{
    public int WorkOrderId { get; set; }

    public int EquipmentId { get; set; }

    public Equipment? Equipment { get; set; }

    public int? MaintenancePlanId { get; set; }

    public MaintenancePlan? MaintenancePlan { get; set; }

    // سررسیدی که این WorkOrder (اگر از یک MaintenancePlan تولید شده) قرار بود پوشش دهد - در لحظه‌ی تولید از MaintenancePlan.NextDueDate کپی می‌شود (کنش
    // maintenance-plan-generate-wo)، پیش از این‌که خودِ Plan آن را جلو ببرد. بدون این فیلد، محاسبه‌ی «به‌موقع تکمیل شد یا دیر» بعداً غیرممکن است چون
    // NextDueDate هر بار جلو می‌رود. برای WorkOrder های اصلاحی/اضطراری/دستی همیشه Null است؛ برای رکوردهای تاریخی پیش از این فیلد هم Null می‌ماند (طبق بند ۳۸:
    // هرگز جعل نمی‌شود).
    public DateTime? DueDate { get; set; }

    public int? SourceWorkRequestId { get; set; }
    public WorkRequest? SourceWorkRequest { get; set; }

    public string WorkOrderNumber { get; set; } = string.Empty;

    // نوع کار Preventive, Corrective, Emergency
    public string WorkOrderType { get; set; } = string.Empty;

    // اولویت Low, Medium, High, Critical
    public string Priority { get; set; } = "Medium";

    // وضعیت Open, Assigned, InProgress, Completed, Closed
    public string Status { get; set; } = "Open";

    public string? AssignedTo { get; set; }

    public int? AssignedTeamId { get; set; }
    public Team? AssignedTeam { get; set; }

    public ICollection<WorkOrderLabor> LaborEntries { get; set; } = new List<WorkOrderLabor>();

    public int? AssignedEmployeeId { get; set; }
    public Employee? AssignedEmployee { get; set; }

    // Leakage, Fracture, Vibration, Overheating, Corrosion, Blockage, ElectricalFault, ...
    public string? FailureModeCode { get; set; }

    // Corrosion, Fatigue, Wear, OperatorError, DesignDeficiency, MaterialDefect, ...
    public string? FailureCauseCode { get; set; }

    public int? FailureModeId { get; set; }
    public FailureMode? FailureModeRef { get; set; }

    public int? FailureCauseId { get; set; }
    public FailureCause? FailureCauseRef { get; set; }

    public string? RootCause { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(500)]
    public string? FailureEffect { get; set; }

    public bool IsHseRelated { get; set; }

    public decimal? DowntimeHours { get; set; }

    public decimal? ContractorCost { get; set; }
    public string? ContractorName { get; set; }

    public DateTime? StartDate { get; set; }

    public DateTime? CompletionDate { get; set; }

    public DateTime? PlannedStart { get; set; }
    public DateTime? PlannedFinish { get; set; }

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;

    // Phase 3B - حاکمیت Work Order (طبق WORKFLOW_PLATFORM_PHASE3A_WORK_ORDER_GOVERNANCE.md): دیسیپلین «مبدأ» و دیسیپلین «مسئول نگهداری» دو مفهوم جدا هستند و
    // هرگز جایگزین هم نمی‌شوند. هر دو با دامنه‌ی سازمانی ذخیره می‌شوند (Engineering/Mechanical ≠ Maintenance/Mechanical). مبدأ در زمان ایجاد/تبدیل Snapshot
    // می‌شود (از کارمند فعلی بعداً استنتاج نمی‌شود). برنامه‌ریز/صادرکننده/مجری/تاییدکننده در WorkflowHistory (نه ستون تکراری) ثبت می‌شوند. رکوردهای Legacy
    // (بدون Instance چرخه‌عمر) همه‌ی این ستون‌ها را Null نگه می‌دارند.
    [MaxLength(30)]
    public string? OriginatingOrganization { get; set; }
    public int? OriginatingDisciplineId { get; set; }
    public Discipline? OriginatingDiscipline { get; set; }
    public int? OriginatingRequestedById { get; set; }

    [MaxLength(30)]
    public string? ResponsibleOrganization { get; set; }
    public int? ResponsibleDisciplineId { get; set; }
    public Discipline? ResponsibleDiscipline { get; set; }
}