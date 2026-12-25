using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Tests.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1110: applies the shipped permission-set definitions to a test database the way the start does (PermissionSetApplier over the system package), in place of the removed C# permission seeders.
/// SCRUM-1150: pass keys to apply only those sets (<see cref="AccessControlGrants"/> in place of AccessControlSeeder phase 3, <see cref="AccessControlPolicies"/> in place of phase 5).</summary>
public static class ShippedPermissionSets
{
    /// <summary>The sets that replaced AccessControlSeeder phase 3 (the discipline-access and client-response grants).</summary>
    public static readonly string[] AccessControlGrants = ["engineering-documents-discipline-access", "document-client-response-access"];

    /// <summary>The sets that replaced AccessControlSeeder phase 5 (the default separation-of-duties policies).</summary>
    public static readonly string[] AccessControlPolicies =
    [
        "engineering-documents-governance", "work-order-governance", "permit-governance", "production-governance",
        "contracts-governance", "procurement-package-governance", "purchase-order-governance",
    ];

    /// <summary>SCRUM-1348: the default access rows of the modules (before: PermissionService and RoleModuleActionService.SeedDefaultsAsync), without the rows of a new role.</summary>
    public static readonly string[] ModuleDefaults =
    [
        "admin-defaults", "ai-defaults", "assets-defaults", "barcode-defaults", "correspondence-defaults", "imports-defaults", "maintenance-defaults", "permits-defaults",
        "production-defaults", "reliability-defaults", "supply-defaults", "warehouse-access", "work-defaults",
    ];

    /// <summary>SCRUM-1348: the access rows a role of the catalogue gets when it is new (before: DefaultPermissions of the C# role catalogue); applied together with the roles, or before them.</summary>
    public static readonly string[] NewRoleDefaults = ["supply-role-defaults", "warehouse-role-defaults"];

    /// <summary>Full and view-only WorkOrder rows for the tests of the permission screens to switch; example data, the shipped rows are in the set work-order-access.</summary>
    public static void AddWorkOrderRows(PEMSDbContext db)
    {
        foreach (var role in new[] { "MaintenanceEngineer", "EngineeringSupervisor", "EngineeringManager", "Viewer" })
        {
            var full = role != "Viewer";
            db.RolePermissions.Add(new() { RoleName = role, ModuleName = "WorkOrder", CanView = true, CanCreate = full, CanEdit = full, CanApprove = full, CanDelete = role == "EngineeringManager" });
        }
    }

    /// <summary>The text of a set of the package beside the tests, unpacked once per run: the package does not change while the tests run.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Texts = new();

    public static Task<IReadOnlyList<string>> ApplyDefaultsAsync(PEMSDbContext db, params string[] more) => ApplyAsync(db, [.. ModuleDefaults, .. more]);

    public static async Task<IReadOnlyList<string>> ApplyAsync(PEMSDbContext db, params string[] keys)
    {
        // SCRUM-1313: each permission set as its own file, whether it ships as one or is held in a container (the package itself holds containers of every kind)
        var source = ShippedDefinitions.Copy;
        string? copy = Path.Combine(Path.GetTempPath(), "pems-permission-sets-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(copy, "permission-set", "core");
        Directory.CreateDirectory(target);
        if (keys.Length > 0)
            foreach (var key in keys.Distinct()) File.WriteAllText(Path.Combine(target, key + ".json"), Texts.GetOrAdd(key, k => ShippedDefinitions.Text("permission-set", k, source)));
        else
            foreach (var set in ShippedDefinitions.All("permission-set", source)) File.WriteAllText(Path.Combine(target, set.Key + ".json"), ShippedDefinitionFiles.Text(set));
        try
        {
            IDefinitionKind[] kinds = [new PermissionSetKind()];
            using var store = new FileDefinitionStore(kinds, new DefinitionLimits(),
                new DefinitionFileOptions { Folder = copy ?? source, Watch = false, FailOnInvalid = false },
                FilesOwnership.For(kinds));
            var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionStore>(store).BuildServiceProvider();
            return await PermissionSetApplier.ApplyAsync(services);
        }
        finally
        {
            if (copy is not null) Directory.Delete(copy, recursive: true);
        }
    }
}
