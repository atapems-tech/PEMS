namespace PEMS.Domain.Entities;

public class RoleModuleAction
{
    public int RoleModuleActionId { get; set; }

    public string RoleName { get; set; } = string.Empty;

    public string Module { get; set; } = string.Empty;

    // مثلاً: View, Create, Submit, Approve, Reject, Issue, Suspend, Resume, Close, Cancel, Revoke
    public string Action { get; set; } = string.Empty;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
