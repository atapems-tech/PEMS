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

    public static async Task ApplyAsync(PEMSDbContext db, params string[] keys)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "definitions-system");
        string? copy = null;
        if (keys.Length > 0)
        {
            copy = Path.Combine(Path.GetTempPath(), "pems-permission-sets-" + Guid.NewGuid().ToString("N"));
            var target = Path.Combine(copy, "permission-set", "core");
            Directory.CreateDirectory(target);
            foreach (var key in keys) File.Copy(Path.Combine(source, "permission-set", "core", key + ".json"), Path.Combine(target, key + ".json"));
        }
        try
        {
            IDefinitionKind[] kinds = [new PermissionSetKind()];
            using var store = new FileDefinitionStore(kinds, new DefinitionLimits(),
                new DefinitionFileOptions { Folder = copy ?? source, Watch = false, FailOnInvalid = false },
                FilesOwnership.For(kinds));
            var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionStore>(store).BuildServiceProvider();
            await PermissionSetApplier.ApplyAsync(services);
        }
        finally
        {
            if (copy is not null) Directory.Delete(copy, recursive: true);
        }
    }
}
