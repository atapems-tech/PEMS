namespace PEMS.Domain.Entities;

/// <summary>The exceptions an administrator sets by hand for what a menu shows; no row means the default (the right of the linked page, MenuVisibility).
/// Hidden is not unauthorized: only the sidebar reads this table, and hiding an item never takes the place of the permission check of the page.</summary>
public class NavigationVisibilityOverride
{
    public int NavigationVisibilityOverrideId { get; set; }

    public int RoleId { get; set; }

    public string ModuleKey { get; set; } = string.Empty;

    public string? ItemKey { get; set; }

    public bool IsVisible { get; set; }

    public string? Reason { get; set; }

    public string? CreatedBy { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public string? ModifiedBy { get; set; }

    public DateTime? ModifiedDate { get; set; }
}
