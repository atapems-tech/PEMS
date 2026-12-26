using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1000 (ADR-0017): the permission-set kind (the sample of the harness) and its refusals: names in the module's namespace, only declared permissions granted, both languages.</summary>
public sealed class PermissionSetTests
{
    private const string Sample = """
        { "module": "ToolLoans",
          "permissions": [
            { "name": "ToolLoans.View", "title": { "fa": "مشاهده امانت‌ها", "en": "View loans" } },
            { "name": "ToolLoans.Create", "title": { "fa": "ثبت امانت", "en": "Request a loan" } },
            { "name": "ToolLoans.Delete", "title": { "fa": "حذف امانت", "en": "Delete a loan" }, "destructive": true } ],
          "roles": [ { "name": "ToolLoans.StoreKeeper", "title": { "fa": "انباردار ابزار", "en": "Tool store keeper" } } ],
          "grants": [
            { "permission": "ToolLoans.View", "roles": ["ToolLoans.StoreKeeper", "Admin"] },
            { "permission": "ToolLoans.Delete", "roles": ["ToolLoans.StoreKeeper"] } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new PermissionSetKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void The_sample_is_valid() => Assert.Empty(Check(Sample));

    [Theory]
    [InlineData("""{ "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ] }""", "/module", "required")]
    [InlineData("""{ "module": "toolLoans", "permissions": [] }""", "/module", "required")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [] }""", "/permissions", "required")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "Users.Delete", "title": { "fa": "ا", "en": "A" } } ] }""", "/permissions/0/name", "invalid-name")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } }, { "name": "ToolLoans.view", "title": { "fa": "ا", "en": "A" } } ] }""", "/permissions/1/name", "duplicate")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "en": "A" } } ] }""", "/permissions/0/title", "missing-translation")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "roles": [ { "name": "Admin", "title": { "fa": "ا", "en": "A" } } ] }""", "/roles/0/name", "invalid-name")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "grants": [ { "permission": "Users.Delete", "roles": ["Admin"] } ] }""", "/grants/0/permission", "not-declared")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "grants": [ { "permission": "ToolLoans.View", "roles": [] } ] }""", "/grants/0/roles", "required")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "users": [] }""", "/users", "unknown-property")]
    public void A_wrong_permission_set_is_refused_with_a_pointer(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Theory]
    [InlineData("""{ "role": "ToolLoans.StoreKeeper", "module": "ToolLoans", "delete": true }""", true)]
    [InlineData("""{ "role": "ToolLoans.StoreKeeper", "module": "ToolLoans", "create": true }""", false)]
    [InlineData("""{ "role": "Viewer", "module": "ToolLoans" }""", true)]   // the row of a role the grant does not name
    public void A_grant_of_a_flag_needs_the_flag_in_the_default_row_of_its_role(string row, bool valid)   // SCRUM-1417
        => Assert.Equal(valid, !Check(Sample.TrimEnd()[..^1] + ", \"matrix\": [ " + row + " ] }").Any(e => e.Pointer == "/grants/1/roles" && e.Code == "not-in-row"));

    [Fact]
    public async Task Every_shipped_grant_is_still_held_after_the_next_start()   // SCRUM-1417: a grant its default row contradicts was switched off
    {
        using var db = PemsDbContextFactory.CreateInMemory("grants-held-" + Guid.NewGuid());
        await ShippedPermissionSets.ApplyAsync(db);
        var given = await db.RolePermissionGrants.CountAsync(g => g.IsActive);
        await PEMS.Persistence.Seed.AccessControlSeeder.SeedFromLegacyAsync(new ServiceCollection().AddSingleton(db).BuildServiceProvider());
        Assert.Empty(await db.RolePermissionGrants.Where(g => !g.IsActive).Select(g => g.RoleId + ":" + g.PermissionId).ToListAsync());
        Assert.True(await db.RolePermissionGrants.CountAsync() >= given);
        var hold = await db.Permissions.SingleAsync(p => p.Name == "WorkOrder.Hold");
        var head = await db.Roles.SingleAsync(r => r.Name == "MNT.DisciplineHead");
        Assert.True(await db.RolePermissionGrants.AnyAsync(g => g.RoleId == head.Id && g.PermissionId == hold.PermissionId && g.IsActive));
    }

    // SCRUM-1150: keepActive grants and separation of duties
    private const string Governed = """
        { "module": "ToolLoans",
          "permissions": [
            { "name": "ToolLoans.Create", "title": { "fa": "ثبت امانت", "en": "Request a loan" } },
            { "name": "ToolLoans.Approve", "title": { "fa": "تأیید امانت", "en": "Approve a loan" }, "destructive": true } ],
          "grants": [ { "permission": "ToolLoans.Approve", "roles": ["Admin"], "keepActive": true } ],
          "separationOfDuties": [
            { "first": "ToolLoans.Create", "second": "ToolLoans.Approve", "description": { "fa": "سازنده‌ی امانت آن را تأیید نمی‌کند.", "en": "The requester does not approve the loan." } } ] }
        """;

    [Fact]
    public void A_set_with_keepActive_and_separation_of_duties_is_valid() => Assert.Empty(Check(Governed));

    [Theory]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "grants": [ { "permission": "ToolLoans.View", "roles": ["Admin"], "keepActive": "yes" } ] }""", "/grants/0/keepActive", "wrong-type")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "separationOfDuties": {} }""", "/separationOfDuties", "wrong-type")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "separationOfDuties": [ { "first": "Users.Create", "second": "ToolLoans.View", "description": { "fa": "ا", "en": "A" } } ] }""", "/separationOfDuties/0/first", "not-declared")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } } ], "separationOfDuties": [ { "first": "ToolLoans.View", "second": "ToolLoans.View", "description": { "fa": "ا", "en": "A" } } ] }""", "/separationOfDuties/0/second", "duplicate")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } }, { "name": "ToolLoans.Edit", "title": { "fa": "ا", "en": "A" } } ], "separationOfDuties": [ { "first": "ToolLoans.View", "second": "ToolLoans.Edit", "description": { "en": "A" } } ] }""", "/separationOfDuties/0/description", "missing-translation")]
    [InlineData("""{ "module": "ToolLoans", "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "ا", "en": "A" } }, { "name": "ToolLoans.Edit", "title": { "fa": "ا", "en": "A" } } ], "separationOfDuties": [ { "first": "ToolLoans.View", "second": "ToolLoans.Edit", "description": { "fa": "ا", "en": "A" }, "scope": "x" } ] }""", "/separationOfDuties/0/scope", "unknown-property")]
    public void A_wrong_keepActive_or_separation_of_duties_is_refused(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void A_set_of_a_module_on_the_four_kinds_grants_the_permissions_its_models_derive()   // SCRUM-1270
    {
        Assert.Empty(Check("""{ "module": "ToolLoans", "roles": [ { "name": "ToolLoans.Keeper", "title": { "fa": "انباردار", "en": "Keeper" } } ], "grants": [ { "permission": "tool-loans.loan.read", "roles": ["ToolLoans.Keeper"] }, { "permission": "tool-loans.board.read", "roles": ["Admin"] } ] }"""));
        Assert.Contains(Check("""{ "module": "ToolLoans", "grants": [ { "permission": "survey.loan.read", "roles": ["Admin"] } ] }"""), e => e.Pointer == "/grants/0/permission" && e.Code == "not-declared");
        Assert.Contains(Check("""{ "module": "ToolLoans", "grants": [ { "permission": "tool-loans.Loan.read", "roles": ["Admin"] } ] }"""), e => e.Pointer == "/grants/0/permission" && e.Code == "not-declared");
        Assert.Equal(["ToolLoans", "Survey", "Part2"], new[] { "tool-loans", "survey", "part-2" }.Select(Slug.PascalName));
        Assert.True(PermissionSetKind.IsDerived("Part2", "part-2.item.read"));   // SCRUM-1412
        Assert.False(PermissionSetKind.IsDerived("Toolloans", "tool-loans.loan.read"));
        Assert.True(PermissionSetKind.IsDerived("Survey", "survey.campaign.delete"));
        Assert.False(PermissionSetKind.IsDerived("Survey", "Survey.View"));
    }

    private static async Task<IReadOnlyList<string>> ApplyAsync(PEMSDbContext db, string payload)
    {
        var folder = Path.Combine(Path.GetTempPath(), "pems-permission-set-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(folder, "permission-set", "core");
        Directory.CreateDirectory(target);
        try
        {
            var envelope = new JsonObject
            {
                ["kind"] = "permission-set", ["key"] = "tool-loans-access", ["appKey"] = "core", ["version"] = 1,
                ["title"] = new JsonObject { ["fa"] = "دسترسی امانت ابزار", ["en"] = "Tool loan access" },
                ["payload"] = JsonNode.Parse(payload),
            };
            await File.WriteAllTextAsync(Path.Combine(target, "tool-loans-access.json"), envelope.ToJsonString());
            IDefinitionKind[] kinds = [new PermissionSetKind()];
            using var store = new FileDefinitionStore(kinds, new DefinitionLimits(),
                new DefinitionFileOptions { Folder = folder, Watch = false, FailOnInvalid = false }, FilesOwnership.For(kinds));
            var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionStore>(store).BuildServiceProvider();
            return await PermissionSetApplier.ApplyAsync(services);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task A_grant_to_a_role_that_does_not_exist_is_a_problem_and_is_written_once_the_role_is_there()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("permission-set-waiting");
        Assert.Contains(await ApplyAsync(db, Sample), p => p.Contains("'Admin' does not exist") && !PEMS.Persistence.Initialization.InstallNote.Is(p));
        db.Roles.Add(new ApplicationRole("Admin") { NormalizedName = "ADMIN" });
        await db.SaveChangesAsync();
        Assert.Empty(await ApplyAsync(db, Sample));
        var admin = db.Roles.Single(r => r.Name == "Admin").Id;
        Assert.True(db.RolePermissionGrants.Any(g => g.RoleId == admin && g.IsActive));
    }

    [Fact]
    public async Task SCRUM_1397_new_default_rows_are_rights_at_once_and_no_stored_grant_changes()
    {
        await using var db = await WithAdminAsync("permission-set-default-rows");
        var set = Sample.Replace("\"grants\":", "\"matrix\": [ { \"role\": \"Admin\", \"module\": \"LoanDesk\", \"edit\": true } ], \"grants\":");
        Assert.Empty(Check(set));
        await ApplyAsync(db, set);
        Assert.Equal(["LoanDesk.Edit", "LoanDesk.View"], (await db.RolePermissionGrants.Where(g => g.IsActive).Join(db.Permissions, g => g.PermissionId, p => p.PermissionId, (g, p) => p.Name).ToListAsync()).Where(n => n.StartsWith("LoanDesk.")).Order());
        await SwitchOffAsync(db, "LoanDesk.Edit");
        // a new row of the matrix: its flags are rights at once, and the switched-off right of the other row stays off
        await ApplyAsync(db, set.Replace("\"matrix\": [", "\"matrix\": [ { \"role\": \"ToolLoans.StoreKeeper\", \"module\": \"ToolLoans\", \"delete\": true },"));
        Assert.Contains(db.RolePermissions, r => r.ModuleName == "ToolLoans");
        bool Active(string name) => db.RolePermissionGrants.Single(g => g.PermissionId == db.Permissions.Single(p => p.Name == name).PermissionId).IsActive;
        Assert.False(Active("LoanDesk.Edit"));
        Assert.True(Active("ToolLoans.Delete"));
    }

    private static async Task<PEMSDbContext> WithAdminAsync(string name)
    {
        var db = PemsDbContextFactory.CreateInMemory(name);
        db.Roles.Add(new ApplicationRole("Admin") { NormalizedName = "ADMIN" });
        await db.SaveChangesAsync();
        return db;
    }

    private static async Task SwitchOffAsync(PEMSDbContext db, string permission)
    {
        var permissionId = (await db.Permissions.SingleAsync(p => p.Name == permission)).PermissionId;
        var grant = await db.RolePermissionGrants.SingleAsync(g => g.PermissionId == permissionId);
        grant.IsActive = false;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Without_the_new_keys_a_switched_off_grant_stays_off_and_no_policy_is_added()
    {
        var db = await WithAdminAsync(nameof(Without_the_new_keys_a_switched_off_grant_stays_off_and_no_policy_is_added));
        await ApplyAsync(db, Sample);
        Assert.Equal(3, await db.RolePermissionGrants.CountAsync(g => g.IsActive));   // View to the store keeper and Admin, Delete to the store keeper
        await SwitchOffAsync(db, "ToolLoans.Delete");

        await ApplyAsync(db, Sample);

        var delete = (await db.Permissions.SingleAsync(p => p.Name == "ToolLoans.Delete")).PermissionId;
        Assert.False((await db.RolePermissionGrants.SingleAsync(g => g.PermissionId == delete)).IsActive);
        Assert.Equal(2, await db.RolePermissionGrants.CountAsync(g => g.IsActive));
        Assert.Empty(await db.SoDPolicies.ToListAsync());
    }

    [Fact]
    public async Task A_keepActive_grant_is_switched_on_again_and_a_policy_is_added_once()
    {
        var db = await WithAdminAsync(nameof(A_keepActive_grant_is_switched_on_again_and_a_policy_is_added_once));
        await ApplyAsync(db, Governed);
        await SwitchOffAsync(db, "ToolLoans.Approve");

        await ApplyAsync(db, Governed);

        Assert.True((await db.RolePermissionGrants.SingleAsync()).IsActive);
        var policy = Assert.Single(await db.SoDPolicies.ToListAsync());
        Assert.True(policy.IsActive);
        Assert.Equal("سازنده‌ی امانت آن را تأیید نمی‌کند.", policy.Description);
    }

    [Fact]
    public async Task A_switched_off_policy_is_left_as_it_is_and_an_active_one_is_added_beside_it()
    {
        // the rule of AccessControlSeeder phase 5: only an active policy for the pair, in either order, counts as present
        var db = await WithAdminAsync(nameof(A_switched_off_policy_is_left_as_it_is_and_an_active_one_is_added_beside_it));
        await ApplyAsync(db, Governed);
        var first = await db.SoDPolicies.SingleAsync();
        first.IsActive = false;
        await db.SaveChangesAsync();

        await ApplyAsync(db, Governed);

        Assert.False((await db.SoDPolicies.SingleAsync(x => x.SoDPolicyId == first.SoDPolicyId)).IsActive);
        Assert.Equal(1, await db.SoDPolicies.CountAsync(x => x.IsActive));
    }

    [Fact]
    public void A_replacement_names_an_old_permission_and_what_replaces_it()   // SCRUM-1270
    {
        Assert.Empty(Check("""{ "module": "ToolLoans", "grants": [ { "permission": "tool-loans.loan.read", "roles": ["Admin"] } ], "replaces": [ { "permission": "ToolLoans.View", "by": ["tool-loans.loan.read"] } ] }"""));
        Assert.Contains(Check("""{ "module": "ToolLoans", "grants": [ { "permission": "tool-loans.loan.read", "roles": ["Admin"] } ], "replaces": [ { "permission": "Survey.View", "by": ["tool-loans.loan.read"] } ] }"""), e => e.Pointer == "/replaces/0/permission" && e.Code == "invalid-name");
        Assert.Contains(Check("""{ "module": "ToolLoans", "grants": [ { "permission": "tool-loans.loan.read", "roles": ["Admin"] } ], "replaces": [ { "permission": "ToolLoans.View", "by": ["survey.loan.read"] } ] }"""), e => e.Pointer == "/replaces/0/by" && e.Code == "not-declared");
        Assert.Contains(Check("""{ "module": "ToolLoans", "grants": [ { "permission": "tool-loans.loan.read", "roles": ["Admin"] } ], "replaces": [ { "permission": "ToolLoans.View", "by": [] } ] }"""), e => e.Pointer == "/replaces/0/by" && e.Code == "required");
        Assert.Contains(Check("""{ "module": "ToolLoans", "grants": [ { "permission": "tool-loans.loan.read", "roles": ["Admin"] } ], "replaces": [ { "permission": "ToolLoans.View", "by": ["tool-loans.loan.read"], "to": 1 } ] }"""), e => e.Pointer == "/replaces/0/to" && e.Code == "unknown-property");
    }

    [Fact]
    public async Task The_grants_of_a_replaced_permission_go_to_every_role_and_a_switched_off_one_stays_off()   // SCRUM-1270
    {
        var db = await WithAdminAsync(nameof(The_grants_of_a_replaced_permission_go_to_every_role_and_a_switched_off_one_stays_off));
        await ApplyAsync(db, """
            { "module": "ToolLoans",
              "permissions": [ { "name": "ToolLoans.View", "title": { "fa": "مشاهده", "en": "View" } }, { "name": "ToolLoans.Manage", "title": { "fa": "مدیریت", "en": "Manage" } } ],
              "roles": [ { "name": "ToolLoans.Keeper", "title": { "fa": "انباردار", "en": "Keeper" } }, { "name": "ToolLoans.Clerk", "title": { "fa": "کارمند", "en": "Clerk" } } ],
              "grants": [ { "permission": "ToolLoans.View", "roles": ["ToolLoans.Keeper", "ToolLoans.Clerk"] }, { "permission": "ToolLoans.Manage", "roles": ["ToolLoans.Keeper"] } ] }
            """);
        // an administrator gave View to a role of their own and switched it off for the clerk
        db.Roles.Add(new ApplicationRole("Auditor") { NormalizedName = "AUDITOR" });
        await db.SaveChangesAsync();
        int Role(string name) => db.Roles.Single(r => r.Name == name).Id;
        int Perm(string name) => db.Permissions.Single(p => p.Name == name).PermissionId;
        var view = Perm("ToolLoans.View");
        var clerk = Role("ToolLoans.Clerk");
        db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = Role("Auditor"), PermissionId = view, IsActive = true });
        (await db.RolePermissionGrants.SingleAsync(g => g.RoleId == clerk && g.PermissionId == view)).IsActive = false;
        // the models of the converted module derive their permissions (ModelPermissions runs before the sets)
        foreach (var (name, action) in new[] { ("tool-loans.loan.read", "read"), ("tool-loans.loan.write", "write") })
            db.Permissions.Add(new Permission { Name = name, ResourceName = "tool-loans.loan", ActionName = action, IsActive = true, CreatedDate = DateTime.Now });
        await db.SaveChangesAsync();

        const string converted = """
            { "module": "ToolLoans",
              "roles": [ { "name": "ToolLoans.Keeper", "title": { "fa": "انباردار", "en": "Keeper" } }, { "name": "ToolLoans.Clerk", "title": { "fa": "کارمند", "en": "Clerk" } } ],
              "replaces": [ { "permission": "ToolLoans.View", "by": ["tool-loans.loan.read"] }, { "permission": "ToolLoans.Manage", "by": ["tool-loans.loan.write"] } ],
              "grants": [ { "permission": "tool-loans.loan.read", "roles": ["ToolLoans.Keeper", "ToolLoans.Clerk"] }, { "permission": "tool-loans.loan.write", "roles": ["ToolLoans.Keeper"] } ] }
            """;
        await ApplyAsync(db, converted);
        await ApplyAsync(db, converted);   // idempotent

        bool? Grant(string role, string permission)
        {
            var roleId = Role(role);
            var permissionId = Perm(permission);
            return db.RolePermissionGrants.AsNoTracking().Where(g => g.RoleId == roleId && g.PermissionId == permissionId).Select(g => (bool?)g.IsActive).SingleOrDefault();
        }
        Assert.True(Grant("Auditor", "tool-loans.loan.read"));           // a custom role keeps its access
        Assert.Null(Grant("Auditor", "tool-loans.loan.write"));
        Assert.False(Grant("ToolLoans.Clerk", "tool-loans.loan.read"));  // switched off before, switched off now
        Assert.True(Grant("ToolLoans.Keeper", "tool-loans.loan.read"));
        Assert.True(Grant("ToolLoans.Keeper", "tool-loans.loan.write"));
    }
}
