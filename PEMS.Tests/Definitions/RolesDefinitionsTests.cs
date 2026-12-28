using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Seed;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>A role is created and deleted by the account service with the parameters of the shipped definitions (its log rows hold the values of the role,
/// which the record engine does not write); the list is read through its model.</summary>
public sealed class RolesDefinitionsTests
{
    private sealed class Access : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private static (OperationInvokeAction Act, string Db) Setup()
    {
        var db = "w1-" + Guid.NewGuid();
        var services = new ServiceCollection();
        services.AddLogging().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new Access());
        services.AddIdentityCore<ApplicationUser>().AddRoles<ApplicationRole>().AddEntityFrameworkStores<PEMSDbContext>();
        services.AddScoped<IUserAdminPageService>(sp => UsersFacade.Service(sp.GetRequiredService<UserManager<ApplicationUser>>(),
            sp.GetRequiredService<RoleManager<ApplicationRole>>(), sp.GetRequiredService<PEMSDbContext>()));
        var scopes = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        return (new OperationInvokeAction(scopes, OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly)), db);
    }

    /// <summary>The payload of a shipped definition file, as the engine reads it.</summary>
    private static JsonObject Shipped(string kind, string key)
        => (JsonObject)PEMS.Tests.TestSupport.ShippedDefinitions.Load(kind, key)!["payload"]!;

    private static ActionInvocation Invoke(string action, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2), "en", ["SystemAdmin"], "hamid", Shipped("action", action)["parameters"]!.AsObject());

    private static string En(PEMS.UI.Abstractions.TranslatableText t) => t.Resolve(new CultureInfo("en"));

    [Fact]
    public void The_roles_list_counts_users_and_active_permissions_and_sorts_by_its_order()
    {
        var p = Shipped("data-source", "roles-grid")["parameters"]!;
        Assert.Equal(["sort-order", "name"], EntityJson.Names(p["sort"]));
        var counts = p["counts"]!.AsArray().OfType<JsonObject>().ToDictionary(c => (string)c["name"]!);
        Assert.Equal(("core.user-role", "role"), ((string?)counts["users"]["recordType"], (string?)counts["users"]["parent"]));
        Assert.Null(counts["users"]["where"]);
        Assert.Equal(("core.role-permission-grant", "role"), ((string?)counts["permissions"]["recordType"], (string?)counts["permissions"]["parent"]));
        Assert.True((bool)counts["permissions"]["where"]!["is-active"]!);   // only the active grants
    }

    [Fact]
    public void The_users_list_is_read_a_page_at_a_time_and_its_export_is_the_general_one()   // SCRUM-1498
    {
        var grid = Shipped("data-source", "users-grid");
        Assert.Equal(("record", "core.user"), ((string?)grid["provider"], (string?)grid["parameters"]!["recordType"]));
        var counts = grid["parameters"]!["counts"]!.AsArray().OfType<JsonObject>().ToDictionary(c => (string)c["name"]!);
        Assert.Equal(("list", "{role.name}"), ((string?)counts["roles"]["measure"], (string?)counts["roles"]["text"]));
        Assert.Equal("$utcnow", (string?)counts["locks"]["where"]!["lockout-end"]!["gt"]);
        var export = Shipped("action", "users-export");
        Assert.Equal(("file.export", "users-grid"), ((string?)export["handler"], (string?)export["parameters"]!["dataSource"]));
        // only active users with the switch on, every user with it off or without it
        var where = grid["parameters"]!["where"]!.AsObject();
        Assert.Equal("""{"is-active":{"in":["true",true]}}""", WhereWords.BindParams(where, _ => "true")!.ToJsonString());
        Assert.Equal("""{"is-active":{"in":["false",true]}}""", WhereWords.BindParams(where, _ => "false")!.ToJsonString());
        Assert.Empty(WhereWords.BindParams(where, _ => null)!);
    }

    [Fact]
    public async Task Creating_a_role_normalizes_the_name_refuses_a_duplicate_and_redirects_to_its_permissions()
    {
        var (create, name) = Setup();
        var ok = await create.ExecuteAsync(Invoke("roles-create", ("name", " Auditor "), ("displayName", "Auditor role"), ("description", "")), CancellationToken.None);
        Assert.True(ok.Ok, ok.FormError?.ToString() + string.Join(",", ok.FieldErrors?.Keys ?? []));
        Assert.Equal("/p/permission-matrix", (string?)Shipped("action", "roles-create")["redirect"]);
        using (var db = PemsDbContextFactory.CreateInMemory(name))
        {
            var role = await db.Roles.SingleAsync();
            Assert.Equal(("Auditor", "AUDITOR"), (role.Name, role.NormalizedName));
            Assert.False(string.IsNullOrEmpty(role.ConcurrencyStamp));
            Assert.Empty(await db.RolePermissionGrants.ToListAsync());         // Default-Deny
        }
        var again = await create.ExecuteAsync(Invoke("roles-create", ("name", "auditor")), CancellationToken.None);
        Assert.Equal("A role with this name already exists.", En(again.FieldErrors!["name"]));
        Assert.False((await create.ExecuteAsync(Invoke("roles-create", ("name", " ")), CancellationToken.None)).Ok);
    }

    [Fact]
    public async Task A_system_role_cannot_be_deleted_and_another_role_can()
    {
        var (delete, name) = Setup();
        using (var db = PemsDbContextFactory.CreateInMemory(name))
        {
            db.Roles.AddRange(new ApplicationRole("SystemAdmin") { NormalizedName = "SYSTEMADMIN", Id = 1 }, new ApplicationRole("Reviewer") { NormalizedName = "REVIEWER", Id = 2, IsSystemRole = true }, new ApplicationRole("Custom") { NormalizedName = "CUSTOM", Id = 3 });
            db.SaveChanges();
        }
        var byName = await delete.ExecuteAsync(Invoke("roles-delete", ("id", "1")), CancellationToken.None);
        var byFlag = await delete.ExecuteAsync(Invoke("roles-delete", ("id", "2")), CancellationToken.None);
        Assert.False(byName.Ok); Assert.False(byFlag.Ok);
        Assert.Equal("System roles cannot be deleted.", En(byName.FormError!));
        Assert.True((await delete.ExecuteAsync(Invoke("roles-delete", ("id", "3")), CancellationToken.None)).Ok);
        Assert.False((await delete.ExecuteAsync(Invoke("roles-delete", ("id", "99")), CancellationToken.None)).Ok);       // no longer exists
        using var after = PemsDbContextFactory.CreateInMemory(name);
        Assert.Equal(["Reviewer", "SystemAdmin"], after.Roles.Select(r => r.Name!).OrderBy(x => x).ToList());
    }

    [Fact]
    public async Task The_roles_of_the_operation_are_enforced_by_the_code_not_by_the_definition()
    {
        var (create, db) = Setup();
        var refused = await create.ExecuteAsync(Invoke("roles-create", ("name", "Sneaky")) with { Roles = ["Viewer"] }, CancellationToken.None);
        Assert.False(refused.Ok);
        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        Assert.Empty(await ctx.Roles.ToListAsync());
    }
}
