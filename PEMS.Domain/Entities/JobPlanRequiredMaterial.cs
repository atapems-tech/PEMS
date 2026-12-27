namespace PEMS.Domain.Entities;

public class JobPlanRequiredMaterial
{
    public int JobPlanRequiredMaterialId { get; set; }

    public int JobPlanId { get; set; }
    public JobPlan? JobPlan { get; set; }

    public int MaterialItemId { get; set; }
    public MaterialItem? MaterialItem { get; set; }

    public decimal RequiredQuantity { get; set; }

    public int? UomId { get; set; }
    public MaterialUOM? Uom { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
