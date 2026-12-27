namespace PEMS.Domain.Entities;

public class FunctionalLocation
{
    public int FunctionalLocationId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Plant { get; set; }

    public string? Area { get; set; }

    public string? Unit { get; set; }

    public int? ParentId { get; set; }

    public FunctionalLocation? Parent { get; set; }

    public ICollection<FunctionalLocation> Children { get; set; }
        = new List<FunctionalLocation>();

    public string? Description { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public bool IsActive { get; set; } = true;
}