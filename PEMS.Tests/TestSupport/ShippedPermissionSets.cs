using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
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

    /// <summary>SCRUM-1348: the default rights of the modules, with the base roles that hold them.</summary>
    public static readonly string[] ModuleDefaults =
    [
        BaseRoles.Set,
        "admin-defaults", "ai-defaults", "assets-defaults", "barcode-defaults", "correspondence-defaults", "imports-defaults", "maintenance-defaults", "permits-defaults",
        "production-defaults", "reliability-defaults", "supply-defaults", "warehouse-access", "work-defaults",
    ];

    /// <summary>SCRUM-1348: the default rights of the base roles of purchasing and warehouse.</summary>
    public static readonly string[] NewRoleDefaults = ["supply-role-defaults", "warehouse-role-defaults"];

    /// <summary>Full and view-only WorkOrder rights for the tests of the permission screens to switch; example data, the shipped rights are in the set work-order-access.</summary>
    public static async Task AddWorkOrderRowsAsync(PEMSDbContext db)
    {
        string[] full = ["WorkOrder.View", "WorkOrder.Create", "WorkOrder.Edit", "WorkOrder.Approve"];
        await StoredRights.SetAsync(db, "MaintenanceEngineer", held: true, full);
        await StoredRights.SetAsync(db, "EngineeringSupervisor", held: true, full);
        await StoredRights.SetAsync(db, "EngineeringManager", held: true, full);
        await StoredRights.SetAsync(db, "Viewer", held: true, "WorkOrder.View");
    }

    /// <summary>The sets of the package beside the tests, read once per run: the package does not change while the tests run.</summary>
    private static readonly Lazy<PublishedDefinition[]> Sets = new(() => ShippedDefinitions.All("permission-set", ShippedDefinitions.Copy)
        .Select(s => new PublishedDefinition(s.Kind, s.Key, s.AppKey, 1, s.PayloadJson, "")).ToArray());

    public static Task<IReadOnlyList<string>> ApplyDefaultsAsync(PEMSDbContext db, params string[] more) => ApplyAsync(db, [.. ModuleDefaults, .. more]);

    public static async Task<IReadOnlyList<string>> ApplyAsync(PEMSDbContext db, params string[] keys)
    {
        var sets = keys.Length == 0 ? Sets.Value : keys.Distinct().Select(k => Sets.Value.Single(s => s.Key == k)).ToArray();
        await using var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionStore>(new StubDefinitionStore(sets)).BuildServiceProvider();
        return await PermissionSetApplier.ApplyAsync(services);
    }
}
