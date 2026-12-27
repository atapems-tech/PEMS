namespace PEMS.Domain.Entities;

public class RolePermission
{
    public int RolePermissionId { get; set; }

    public string RoleName { get; set; } = string.Empty;

    // نام ماژول، مثلاً: VDR, EngineeringDocuments, Contracts, MaterialRequisition, Equipment
    public string ModuleName { get; set; } = string.Empty;

    public bool CanView { get; set; } = true;
    public bool CanCreate { get; set; }
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanApprove { get; set; }

    public bool CanManualNumber { get; set; }

    public bool CanFreeze { get; set; }
    public bool CanUnfreeze { get; set; }

    public bool CanHold { get; set; }
    public bool CanReleaseHold { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
