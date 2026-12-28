namespace PEMS.Domain.Entities;

public class Permission
{
    /// <summary>The rights every module may have, the columns of the permission matrix.</summary>
    public static readonly IReadOnlyList<string> Standard =
        ["View", "Create", "Edit", "Delete", "Approve", "ManualNumber", "Freeze", "Unfreeze", "Hold", "ReleaseHold"];

    private static readonly HashSet<string> Destructive = new(StringComparer.OrdinalIgnoreCase)
    {
        "Delete", "Cancel", "Reject", "Approve", "Issue", "Close", "Freeze", "Unfreeze", "Hold", "ReleaseHold",
        "Revoke", "Isolate", "Deisolate", "Suspend", "Resume",
    };

    /// <summary>The right <c>Resource.Action</c>, when a role gets it before anything declared it.</summary>
    public static Permission Of(string name)
    {
        var dot = name.LastIndexOf('.');
        return new() { Name = name, ResourceName = name[..dot], ActionName = name[(dot + 1)..], IsDestructive = Destructive.Contains(name[(dot + 1)..]) };
    }

    public int PermissionId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string ResourceName { get; set; } = string.Empty;

    public string ActionName { get; set; } = string.Empty;

    public bool IsDestructive { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = Clock.Now;
}
