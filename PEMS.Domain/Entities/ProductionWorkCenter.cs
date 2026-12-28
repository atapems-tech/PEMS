using System.ComponentModel.DataAnnotations;
using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class ProductionWorkCenter : BaseEntity
{
    public int ProductionWorkCenterId { get; set; }

    [MaxLength(30)]
    public string Code { get; set; } = string.Empty;

    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    public int FunctionalLocationId { get; set; }
    public FunctionalLocation? FunctionalLocation { get; set; }

    public int? EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
