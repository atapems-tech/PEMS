using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

public class Warehouse : BaseEntity
{
    public int WarehouseId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<StorageLocation> Locations { get; set; } = new List<StorageLocation>();
}
