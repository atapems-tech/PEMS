using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Security;

namespace PEMS.Tests.Authorization;

/// <summary>
/// The set platform-roles (SCRUM-1151): the seed runs twice without harm and only adds, stored data stays, no role gains rights in another domain, and
/// a new role leads to its permissions and its menu. A real seed on a database in memory, as in NavigationVisibilityTests.
/// </summary>
public class RoleCatalogTests
{
    private static int BaselineCount => BaseRoles.All.Count;

    private static async Task<List<string>> NamesAsync(PEMSDbContext ctx) => await ctx.Roles.Select(r => r.Name!).ToListAsync();

    /// <summary>The base roles with the default rights of the modules, as an install gives them.</summary>
    private static async Task<(PEMSDbContext Ctx, PermissionService Perm, AccessControlService Access)> StartupLikeAsync(string db)
    {
        var ctx = PemsDbContextFactory.CreateInMemory($"RoleCatalog_{db}");
        foreach (var roleName in BaseRoles.OfPlatform)
            ctx.Roles.Add(new ApplicationRole(roleName) { NormalizedName = roleName.ToUpperInvariant() });
        await ctx.SaveChangesAsync();

        var access = new AccessControlService(ctx);
        var perm = new PermissionService(ctx, access);
        await ShippedPermissionSets.ApplyDefaultsAsync(ctx, ShippedPermissionSets.NewRoleDefaults);
        return (ctx, perm, access);
    }

    // ---------------- The catalog ----------------

    [Fact]
    public void Catalog_Invariants_UniqueNamesAndValidMetadata()
    {
        var defs = BaseRoles.All;
        Assert.Equal(23, defs.Count);
        Assert.Equal(defs.Count, BaseRoles.Names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(defs.Count, defs.Select(d => (int)d["sortOrder"]!).Distinct().Count());
        Assert.All(defs, d =>
        {
            Assert.True((bool)d["system"]!);   // what protects it: a base role is never deleted
            Assert.False(string.IsNullOrWhiteSpace((string?)d["domain"]));
            Assert.Contains((string?)d["category"], new[] { "Platform", "Domain", "Functional", "ReadOnly" });
            foreach (var text in new[] { "title", "description" })
                foreach (var language in new[] { "fa", "en" }) Assert.False(string.IsNullOrWhiteSpace((string?)d[text]![language]));
        });
        // every role of the whole product and the roles of maintenance and operation are in the catalog
        var workOrderRoles = ((System.Text.Json.Nodes.JsonArray)ShippedDefinitions.Payload("permission-set", "work-order-access")["grants"]!).SelectMany(g => (System.Text.Json.Nodes.JsonArray)g!["roles"]!)
            .Select(r => (string)r!).Where(r => r.StartsWith("MNT.", StringComparison.Ordinal) || r.StartsWith("OPS.", StringComparison.Ordinal)).Distinct().ToList();
        Assert.Equal(7, workOrderRoles.Count);
        foreach (var n in BaseRoles.OfPlatform.Concat(workOrderRoles))
            Assert.Contains(n, BaseRoles.Names);
    }

    /// <summary>The rights the sets give to the roles of purchasing and warehouse: (role, resource) and the actions.</summary>
    private static ILookup<(string Role, string Resource), string> NewRoleRights() => ShippedPermissionSets.NewRoleDefaults
        .SelectMany(k => ShippedDefinitions.Payload("permission-set", k)["grants"]!.AsArray())
        .SelectMany(g => EntityJson.Names(g!["roles"]).Select(r => (Role: r, Right: ((string)g["permission"]!).Split('.'))))
        .ToLookup(x => (x.Role, x.Right[0]), x => x.Right[1]);

    [Fact]
    public void NewRoles_NeverCombineCreateAndApproveOnOneModule_SeparationByDesign()
        => Assert.DoesNotContain(NewRoleRights(), r => r.Contains("Create") && r.Contains("Approve"));

    [Fact]
    public void NewRoles_ContainNoAdministrativeModules()
    {
        var forbidden = new[] { "Definitions", "Users", "Roles", "PermissionMatrix", "Setup", "WorkOrder", "Permit" };
        Assert.Equal(15, NewRoleRights().Count);
        Assert.DoesNotContain(NewRoleRights(), r => forbidden.Contains(r.Key.Resource));
    }

    // ---------------- The seed: new, again, existing ----------------

    [Fact]
    public async Task FreshDatabase_CreatesAllBaselineRoles_WithMetadata()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("RoleCatalog_fresh");

        Assert.Empty(await BaseRoles.ApplyAsync(ctx));

        var roles = await ctx.Roles.ToListAsync();
        Assert.Equal(BaselineCount, roles.Count);
        Assert.All(roles, r =>
        {
            Assert.True(r.IsSystemRole);
            Assert.False(string.IsNullOrWhiteSpace(r.Domain));
            Assert.False(string.IsNullOrWhiteSpace(r.Category));
            Assert.False(string.IsNullOrWhiteSpace(r.DisplayName));
            Assert.True(r.SortOrder > 0);
        });
        Assert.Contains(roles, r => r.Name == BaseRoles.WarehouseStorekeeper);
        Assert.Contains(roles, r => r.Name == BaseRoles.WarehouseManager);
    }

    [Fact]
    public async Task SecondRun_IsIdempotent_NoDuplicatesNoChanges()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("RoleCatalog_idem");
        await BaseRoles.ApplyAsync(ctx);
        var before = await ctx.Roles.AsNoTracking().OrderBy(r => r.Id).Select(r => new { r.Id, r.Name, r.DisplayName, r.Description, r.Domain, r.Category, r.SortOrder }).ToListAsync();
        var grantsBefore = await ctx.RolePermissionGrants.CountAsync();
        var navBefore = await ctx.NavigationVisibilityOverrides.CountAsync();

        await BaseRoles.ApplyAsync(ctx);

        Assert.Equal(before, await ctx.Roles.AsNoTracking().OrderBy(r => r.Id).Select(r => new { r.Id, r.Name, r.DisplayName, r.Description, r.Domain, r.Category, r.SortOrder }).ToListAsync());
        Assert.Equal(grantsBefore, await ctx.RolePermissionGrants.CountAsync());
        Assert.Equal(navBefore, await ctx.NavigationVisibilityOverrides.CountAsync());
        Assert.Equal(BaselineCount, await ctx.Roles.CountAsync());
    }

    [Fact]
    public async Task ExistingDatabase_AddsMissingRoles_BackfillsOnlyEmptyMetadata_PreservesAdminEdits()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("RoleCatalog_existing");
        ctx.Roles.Add(new ApplicationRole(BaseRoles.QAManager) { NormalizedName = "QAMANAGER", DisplayName = "مدیر کیفیت (ویرایش مدیر)", Description = "admin wrote this" });
        ctx.Roles.Add(new ApplicationRole("MNT.Manager") { NormalizedName = "MNT.MANAGER" }); // as in a live database: DisplayName and Description are empty
        await ctx.SaveChangesAsync();

        await BaseRoles.ApplyAsync(ctx);

        Assert.Equal(BaselineCount, (await NamesAsync(ctx)).Count);

        var qa = await ctx.Roles.SingleAsync(r => r.Name == BaseRoles.QAManager);
        Assert.Equal("مدیر کیفیت (ویرایش مدیر)", qa.DisplayName);     // what an administrator wrote stays
        Assert.Equal("admin wrote this", qa.Description);
        Assert.Equal("Quality", qa.Domain);          // only the empty ones are filled

        var mnt = await ctx.Roles.SingleAsync(r => r.Name == "MNT.Manager");
        Assert.Equal("Maintenance Manager", mnt.DisplayName);          // it was null
        Assert.True(mnt.IsSystemRole);
    }

    [Fact]
    public async Task CustomRole_IsUntouched_AndReportedWhenLookingLikeBaseline()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("RoleCatalog_custom");
        ctx.Roles.Add(new ApplicationRole("MyPlantRole") { NormalizedName = "MYPLANTROLE", DisplayName = "My Plant Role" });
        ctx.Roles.Add(new ApplicationRole("Maintenance Manager") { NormalizedName = "MAINTENANCE MANAGER" });
        ctx.Roles.Add(new ApplicationRole("ENGINEERING_MANAGER") { NormalizedName = "ENGINEERING_MANAGER" });
        await ctx.SaveChangesAsync();

        var told = await BaseRoles.ApplyAsync(ctx);

        var plant = await ctx.Roles.SingleAsync(r => r.Name == "MyPlantRole");
        Assert.False(plant.IsSystemRole);
        Assert.Null(plant.Domain);
        Assert.Null(plant.Description);
        Assert.Equal(3, await ctx.Roles.CountAsync(r => !r.IsSystemRole));   // no role of the customer is changed or merged

        Assert.Contains(told, t => t.Contains("'Maintenance Manager'") && t.Contains("'MNT.Manager'"));
        Assert.Contains(told, t => t.Contains("'ENGINEERING_MANAGER'") && t.Contains($"'{SystemRoles.EngineeringManager}'"));
        Assert.Equal(2, told.Count);
        Assert.All(told, t => Assert.True(PEMS.Persistence.Initialization.InstallNote.Is(t)));   // told, and the install is done
    }

    [Theory]
    [InlineData("wh.manager", "WH.MANAGER", "WH.Manager")]
    [InlineData("Mnt.Expert", "MNT.EXPERT", "MNT.Expert")]
    [InlineData("ops.issueauthority", "OPS.ISSUEAUTHORITY", "OPS.IssueAuthority")]
    public async Task CaseVariantCustomRole_IsAdoptedNotDuplicated(string existingName, string normalized, string baseline)
    {
        // AspNetRoles has a unique index on NormalizedName: a second INSERT would stop the start
        var ctx = PemsDbContextFactory.CreateInMemory($"RoleCatalog_case_{existingName}");
        ctx.Roles.Add(new ApplicationRole(existingName) { NormalizedName = normalized });
        await ctx.SaveChangesAsync();

        for (var run = 0; run < 2; run++) await ShippedPermissionSets.ApplyAsync(ctx, [.. ShippedPermissionSets.NewRoleDefaults, BaseRoles.Set]);

        Assert.DoesNotContain(baseline, await NamesAsync(ctx));
        Assert.Equal(1, await ctx.Roles.CountAsync(r => r.NormalizedName == normalized));      // no second role is made
        Assert.Equal(BaselineCount, await ctx.Roles.CountAsync());
        var adoptedId = (await ctx.Roles.SingleAsync(r => r.NormalizedName == normalized)).Id;
        Assert.Empty(await ctx.NavigationVisibilityOverrides.Where(o => o.RoleId == adoptedId).ToListAsync());
        Assert.True((await ctx.Roles.SingleAsync(r => r.Id == adoptedId)).IsSystemRole);          // it counts as a basic role and is protected
    }

    [Fact]
    public async Task ExistingUsersAndAssignments_AreNotTouched_AndNoUserIsAddedToAnyNewRole()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("RoleCatalog_users");
        var admin = new ApplicationRole(SystemRoles.SystemAdmin) { NormalizedName = "SYSTEMADMIN" };
        ctx.Roles.Add(admin);
        ctx.Users.Add(new ApplicationUser { Id = 1, UserName = "admin" });
        await ctx.SaveChangesAsync();
        ctx.UserRoles.Add(new IdentityUserRole<int> { UserId = 1, RoleId = admin.Id });
        await ctx.SaveChangesAsync();

        await BaseRoles.ApplyAsync(ctx);
        await BaseRoles.ApplyAsync(ctx);

        var assignments = await ctx.UserRoles.ToListAsync();
        Assert.Single(assignments);
        Assert.Equal(admin.Id, assignments[0].RoleId);
        Assert.False(await ctx.RolePermissionGrants.AnyAsync(g => g.RoleId == admin.Id));   // SystemAdmin needs no stored right
    }

    [Fact]
    public async Task ExistingPermissions_AreNotChanged_ByCatalogSeeding()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("RoleCatalog_perms");
        await ShippedPermissionSets.ApplyDefaultsAsync(ctx);
        var before = await StoredRights.RowsAsync(ctx);

        await BaseRoles.ApplyAsync(ctx);

        Assert.Equal(before, await StoredRights.RowsAsync(ctx));
    }

    [Fact]
    public async Task AdminCustomizationOfANewRole_SurvivesReseed()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("RoleCatalog_customize");
        async Task StartAsync()   // the default rights of the roles and the roles in one run, as the install does
            => await ShippedPermissionSets.ApplyAsync(ctx, [.. ShippedPermissionSets.NewRoleDefaults, "barcode-defaults", BaseRoles.Set]);
        await StartAsync();

        var store = BaseRoles.WarehouseStorekeeper;
        Assert.Equal(5, (await StoredRights.RowsAsync(ctx)).Where(r => r.Role == store).Select(r => r.Resource).Distinct().Count());
        await StoredRights.SetAsync(ctx, store, held: false, "Barcode.View", "Barcode.Create", "StoreRequisition.Create");

        await StartAsync();

        Assert.Empty(await StoredRights.HeldAsync(ctx, store, "Barcode"));
        Assert.Equal(["View"], await StoredRights.HeldAsync(ctx, store, "StoreRequisition"));
    }

    // ---------------- The rights as they work: allowed and refused ----------------

    [Fact]
    public async Task SCRUM547_The_warehouse_manager_resolves_holds_and_the_buyer_opens_the_IRN_but_neither_approves_QA()
    {
        var (_, perm, _) = await StartupLikeAsync(nameof(SCRUM547_The_warehouse_manager_resolves_holds_and_the_buyer_opens_the_IRN_but_neither_approves_QA));
        var manager = new[] { BaseRoles.WarehouseManager };
        var buyer = new[] { BaseRoles.ProcurementBuyer };

        Assert.True(await perm.HasPermissionAsync(manager, "IRN", "Edit"));     // Hold resolution
        Assert.False(await perm.HasPermissionAsync(manager, "IRN", "Create"));
        Assert.True(await perm.HasPermissionAsync(buyer, "IRN", "View"));       // close short / replacement decision
        Assert.False(await perm.HasPermissionAsync(buyer, "IRN", "Edit"));
        foreach (var role in new[] { manager, buyer })
            Assert.False(await perm.HasPermissionAsync(role, "IRN", "Approve"));   // QA approval stays with QAManager
    }

    [Fact]
    public void SCRUM547_Existing_databases_get_the_two_IRN_grants_once_through_a_data_migration()
    {
        var file = Directory.GetFiles(Path.Combine(PEMS.Tests.TestSupport.SupportedReleases.RepoRoot(), "PEMS.Migrations", "Migrations"), "*_Scrum547IrnDefaultGrants.cs")
            .Single(f => !f.EndsWith(".Designer.cs", StringComparison.Ordinal));
        var sql = File.ReadAllText(file).Replace("\r\n", "\n");

        Assert.Contains("SET [CanView] = 1, [CanEdit] = 1\nWHERE [RoleName] = N'WH.Manager' AND [ModuleName] = N'IRN'", sql);
        Assert.Contains("SELECT N'PRC.Buyer', N'IRN', 1, 0, 0, 0, 0", sql);
        Assert.Contains("NOT EXISTS (SELECT 1 FROM [RolePermissions] WHERE [RoleName] = N'PRC.Buyer' AND [ModuleName] = N'IRN')", sql);
        Assert.DoesNotContain("DELETE FROM", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Storekeeper_And_WarehouseManager_HaveSeparatedAuthority_AndNothingElse()
    {
        var (_, perm, _) = await StartupLikeAsync(nameof(Storekeeper_And_WarehouseManager_HaveSeparatedAuthority_AndNothingElse));
        var keeper = new[] { BaseRoles.WarehouseStorekeeper };
        var manager = new[] { BaseRoles.WarehouseManager };

        // the storekeeper creates and edits but does not approve
        Assert.True(await perm.HasPermissionAsync(keeper, "StoreRequisition", "Create"));
        Assert.True(await perm.HasPermissionAsync(keeper, "MaterialItem", "Create"));
        Assert.True(await perm.HasPermissionAsync(keeper, "IRN", "Create"));
        Assert.False(await perm.HasPermissionAsync(keeper, "StoreRequisition", "Approve"));
        Assert.False(await perm.HasPermissionAsync(keeper, "IRN", "Approve"));   // quality control is separate

        // the manager approves but does not create
        Assert.True(await perm.HasPermissionAsync(manager, "StoreRequisition", "Approve"));
        Assert.True(await perm.HasPermissionAsync(manager, "StoreRequisition", "Create"));   // SCRUM-1348: from the action rows, which the start always added and this test left out before
        Assert.False(await perm.HasPermissionAsync(manager, "IRN", "Approve"));

        // neither has work orders, permits, the workflows, the setup or contracts
        foreach (var role in new[] { keeper, manager })
        {
            Assert.False(await perm.HasPermissionAsync(role, "WorkOrder", "FinalApprove"));
            Assert.False(await perm.HasPermissionAsync(role, "WorkOrder", "Approve"));
            Assert.False(await perm.HasPermissionAsync(role, "Definitions", "Publish"));
            Assert.False(await perm.HasPermissionAsync(role, "Setup", "View"));
            Assert.False(await perm.HasPermissionAsync(role, "Contracts", "Approve"));
        }
    }

    [Fact]
    public async Task NoNonAdminRole_MayPublishDefinitions_ManagerCannotBecomeSystemAdmin()
    {
        var (ctx, perm, _) = await StartupLikeAsync(nameof(NoNonAdminRole_MayPublishDefinitions_ManagerCannotBecomeSystemAdmin));

        var wfHolders = await (from g in ctx.RolePermissionGrants
                               join p in ctx.Permissions on g.PermissionId equals p.PermissionId
                               join r in ctx.Roles on g.RoleId equals r.Id
                               where g.IsActive && p.ResourceName == "Definitions" && p.ActionName == "Publish"
                               select r.Name).Distinct().ToListAsync();
        Assert.DoesNotContain(wfHolders, n => n != SystemRoles.SystemAdmin);

        // the managers of a domain are never SystemAdmin and have no bypass
        foreach (var manager in new[] { "MNT.Manager", SystemRoles.EngineeringManager, BaseRoles.ContractManager, BaseRoles.WarehouseManager })
            Assert.False(await perm.HasPermissionAsync(new[] { manager }, "Definitions", "Publish"));
    }
}
