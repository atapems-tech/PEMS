namespace PEMS.Domain.Entities;

public class Permission
{
    public int PermissionId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ResourceName { get; set; } = string.Empty;

    public string ActionName { get; set; } = string.Empty;

    public bool IsDestructive { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
