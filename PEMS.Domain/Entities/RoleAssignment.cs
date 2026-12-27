using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>A role given to one user, with a scope and a period. It is not kept in AspNetUserRoles, because that table is baked into the cookie at login
/// and is not read again per request: the older role checks would silently ignore a scope or an expiry. AccessControlService reads this table live.
/// AccessControlSeeder gives every existing AspNetUserRoles row a global, unlimited assignment.</summary>
public class RoleAssignment : BaseEntity
{
    public int RoleAssignmentId { get; set; }

    // FK به ApplicationUser.Id (AspNetUsers)
    public int UserId { get; set; }

    // FK به ApplicationRole.Id (AspNetRoles)
    public int RoleId { get; set; }

    // Global, Department, Discipline, Project, Plant, Area, Warehouse, Shift, Document, RecordOwner
    public string ScopeType { get; set; } = "Global";

    // مقدار Scope (مثلاً شناسه‌ی Discipline/Department/Project) - Global یعنی بدون محدودیت
    public string? ScopeValue { get; set; }

    public DateTime? EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }

    // Direct, Delegated, Emergency
    public string AssignmentType { get; set; } = "Direct";

    public int? DelegatedByUserId { get; set; }

    public string? Reason { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
