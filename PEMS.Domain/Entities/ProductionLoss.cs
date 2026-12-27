namespace PEMS.Domain.Entities;

public class ProductionLoss
{
    public int ProductionLossId { get; set; }

    public int ProductionRunId { get; set; }
    public ProductionRun? ProductionRun { get; set; }

    public decimal Quantity { get; set; }

    public int? UomId { get; set; }
    public MaterialUOM? Uom { get; set; }

    // ProcessLoss, MaterialLoss, Reject, Waste, Rework, Other - فهرست کنترل‌شده،
    // ProductionLossCategories.All در لایه‌ی Application/Persistence اعتبارسنجی می‌شود
    public string LossCategory { get; set; } = string.Empty;

    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }

    public DateTime TransactionDate { get; set; } = DateTime.Now;

    public string? Notes { get; set; }
}
