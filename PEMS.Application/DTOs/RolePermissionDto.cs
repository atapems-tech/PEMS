namespace PEMS.Application.DTOs;

/// <summary>What a role may do in one module: a row of the permission matrix, and what a save of a whole role posts per module.</summary>
public class ModulePermissionInput
{
    public string ModuleName { get; set; } = "";
    public bool CanView { get; set; }
    public bool CanCreate { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanApprove { get; set; }
    public bool CanManualNumber { get; set; }
    public bool CanFreeze { get; set; }
    public bool CanUnfreeze { get; set; }
    public bool CanHold { get; set; }
    public bool CanReleaseHold { get; set; }
}

/// <summary>A row of the matrix with its key and its role.</summary>
public class RolePermissionDto : ModulePermissionInput
{
    public int RolePermissionId { get; set; }
    public string RoleName { get; set; } = "";
}
