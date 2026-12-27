using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class KpiTarget : BaseEntity
{
    public int KpiTargetId { get; set; }

    public string KpiKey { get; set; } = string.Empty;

    public decimal TargetValue { get; set; }

    public decimal? WarnValue { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public DateTime? ModifiedDate { get; set; }
}
