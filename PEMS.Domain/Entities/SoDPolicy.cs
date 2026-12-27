namespace PEMS.Domain.Entities;

/// <summary>"Permission A conflicts with permission B": who did A on a record may not do B on the same record (for example create and approve). The
/// policies are data. Whether the user did A before is read from AuthorizationAuditLog, where AccessControlService.AuthorizeAsync writes every allowed
/// action; AuditLog only knows inserts, updates and deletes.</summary>
public class SoDPolicy
{
    public int SoDPolicyId { get; set; }

    public int PermissionAId { get; set; }
    public Permission? PermissionA { get; set; }

    public int PermissionBId { get; set; }
    public Permission? PermissionB { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
