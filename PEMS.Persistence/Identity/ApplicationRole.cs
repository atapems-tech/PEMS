using Microsoft.AspNetCore.Identity;

namespace PEMS.Persistence.Identity;

/// <summary>A role of the system, on ASP.NET Core Identity (table AspNetRoles).</summary>
public class ApplicationRole : IdentityRole<int>
{
    public ApplicationRole() { }

    public ApplicationRole(string roleName) : base(roleName) { }

    // the name people see; the Name of Identity itself is English without spaces
    public string? DisplayName { get; set; }

    public string? Description { get; set; }

    // What the role catalogue says about the role. Name stays the fixed key; Domain and Category only describe the responsibility (an organization or a
    // discipline is a scope and is never part of a role).
    public string? Domain { get; set; }

    public string? Category { get; set; }

    public bool IsSystemRole { get; set; }

    public int SortOrder { get; set; }
}
