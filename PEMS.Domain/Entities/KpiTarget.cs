using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>
/// The table of the model reliability.kpi-target: the target set for a KPI. The KPIs themselves (key, unit, direction, default target) are the rows of the
/// data source kpi-catalog.
/// </summary>
public class KpiTarget : BaseEntity
{
    public int KpiTargetId { get; set; }

    /// <summary>The key of the KPI in kpi-catalog (pm_compliance).</summary>
    public string KpiKey { get; set; } = string.Empty;

    public decimal TargetValue { get; set; }

    /// <summary>
    /// آستانه‌ی «نزدیک به هدف»؛ برای شاخص «بیشتر بهتر» کمتر از هدف و برای «کمتر بهتر» بیشتر از هدف. null = فقط محقق/نشده.
    /// </summary>
    public decimal? WarnValue { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public DateTime? ModifiedDate { get; set; }
}
