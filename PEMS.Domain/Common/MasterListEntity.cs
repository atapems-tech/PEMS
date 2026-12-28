namespace PEMS.Domain.Common;

/// <summary>A row of a master list: a code with its names, whether the product shipped it, whether it is in use, and its place in the list.</summary>
public abstract class MasterListEntity : BaseEntity
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? NameFa { get; set; }

    public string? Description { get; set; }

    public bool IsSystemDefault { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }

    public DateTime CreatedDate { get; set; } = Clock.Now;
}
