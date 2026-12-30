namespace PEMS.Persistence.Identity;

/// <summary>The names of the roles the platform itself asks for. All base roles, with titles and descriptions, are in the definition platform-roles (the
/// permission set of the module admin); there <c>system</c> says that a role is never deleted (<see cref="ApplicationRole.IsSystemRole"/>).</summary>
public static class SystemRoles
{
    public const string SystemAdmin = "SystemAdmin";
    public const string EngineeringManager = "EngineeringManager";
}
