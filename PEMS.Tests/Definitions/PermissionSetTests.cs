using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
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

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new PermissionSetPart().Validate(payload, new DefinitionLimits());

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

    [Fact]
    public async Task Every_shipped_grant_is_held_after_the_install()   // SCRUM-1417
    {
        using var db = PemsDbContextFactory.CreateInMemory("grants-held-" + Guid.NewGuid());
        await ShippedPermissionSets.ApplyAsync(db);
        var rows = await StoredRights.RowsAsync(db);
        Assert.All(rows, r => Assert.True(r.Held, r.ToString()));
        Assert.Contains(rows, r => r is { Role: "MNT.DisciplineHead", Resource: "WorkOrder", Action: "Hold" });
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
        Assert.True(PermissionSetPart.IsDerived("Part2", "part-2.item.read"));   // SCRUM-1412
        Assert.False(PermissionSetPart.IsDerived("Toolloans", "tool-loans.loan.read"));
        Assert.True(PermissionSetPart.IsDerived("Survey", "survey.campaign.delete"));
        Assert.False(PermissionSetPart.IsDerived("Survey", "Survey.View"));
    }

    private static Task<IReadOnlyList<string>> ApplyAsync(PEMSDbContext db, string payload)
        => PermissionSetApplier.ApplyAsync(new ServiceCollection().AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("permission-set", "tool-loans-access", "core", 1, payload, ""))).BuildServiceProvider());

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
    public async Task A_right_of_a_resource_needs_no_line_of_its_own_and_a_new_grant_changes_no_stored_one()   // SCRUM-1397, SCRUM-1491
    {
        await using var db = await WithAdminAsync("permission-set-default-rows");
        var set = Sample.Replace("\"grants\": [", "\"resources\": [\"LoanDesk\"], \"grants\": [ { \"permission\": \"LoanDesk.View\", \"roles\": [\"Admin\"] }, { \"permission\": \"LoanDesk.Edit\", \"roles\": [\"Admin\"] },");
        Assert.Empty(Check(set));
        await ApplyAsync(db, set);
        Assert.Equal(["Edit", "View"], await StoredRights.HeldAsync(db, "Admin", "LoanDesk"));
        await SwitchOffAsync(db, "LoanDesk.Edit");
        // a new grant is a right at once, and the switched-off right stays off
        await ApplyAsync(db, set.Replace("\"grants\": [", "\"grants\": [ { \"permission\": \"ToolLoans.Create\", \"roles\": [\"ToolLoans.StoreKeeper\"] },"));
        Assert.Equal(["View"], await StoredRights.HeldAsync(db, "Admin", "LoanDesk"));
        Assert.Contains("Create", await StoredRights.HeldAsync(db, "ToolLoans.StoreKeeper", "ToolLoans"));
    }

    [Fact]
    public async Task A_right_the_product_takes_back_goes_and_one_an_administrator_gave_stays()   // SCRUM-1565
    {
        await using var db = await WithAdminAsync("permission-set-taken-back");
        await ApplyAsync(db, Sample);
        var (keeper, admin) = (await db.Roles.SingleAsync(r => r.Name == "ToolLoans.StoreKeeper"), await db.Roles.SingleAsync(r => r.Name == "Admin"));
        db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = admin.Id, PermissionId = (await db.Permissions.SingleAsync(p => p.Name == "ToolLoans.Create")).PermissionId, IsActive = true });
        await db.SaveChangesAsync();

        var next = Sample.Replace("[\"ToolLoans.StoreKeeper\", \"Admin\"]", "[\"Admin\"]");
        await ApplyAsync(db, next);
        Assert.Equal(["Delete"], await StoredRights.HeldAsync(db, "ToolLoans.StoreKeeper", "ToolLoans"));
        Assert.Equal(["Create", "View"], await StoredRights.HeldAsync(db, "Admin", "ToolLoans"));

        (await db.RolePermissionGrants.SingleAsync(g => g.RoleId == keeper.Id && g.Permission!.Name == "ToolLoans.View")).IsActive = true;   // the administrator gives it again
        await db.SaveChangesAsync();
        await ApplyAsync(db, next);
        Assert.Equal(["Delete", "View"], await StoredRights.HeldAsync(db, "ToolLoans.StoreKeeper", "ToolLoans"));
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
    public async Task A_rule_with_another_second_right_ends_the_stored_one()
    {
        var db = await WithAdminAsync(nameof(A_rule_with_another_second_right_ends_the_stored_one));
        await ApplyAsync(db, Governed);

        await ApplyAsync(db, Governed.Replace("ToolLoans.Approve", "ToolLoans.Confirm")
            .Replace("\"second\": \"ToolLoans.Confirm\",", "\"second\": \"ToolLoans.Confirm\", \"insteadOf\": \"ToolLoans.Approve\","));

        var left = Assert.Single(await db.SoDPolicies.Include(p => p.PermissionA).Include(p => p.PermissionB).Where(p => p.IsActive).ToListAsync());
        Assert.Contains("ToolLoans.Confirm", new[] { left.PermissionA!.Name, left.PermissionB!.Name });
        Assert.Equal(2, await db.SoDPolicies.CountAsync());
    }

    [Fact]
    public async Task A_separation_of_duties_an_administrator_switched_off_stays_off()   // SCRUM-1469
    {
        var db = await WithAdminAsync(nameof(A_separation_of_duties_an_administrator_switched_off_stays_off));
        await ApplyAsync(db, Governed);
        var first = await db.SoDPolicies.SingleAsync();
        first.IsActive = false;
        await db.SaveChangesAsync();

        await ApplyAsync(db, Governed);

        Assert.False((await db.SoDPolicies.SingleAsync()).IsActive);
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
