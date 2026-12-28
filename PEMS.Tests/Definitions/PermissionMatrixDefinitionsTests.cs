using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Seed;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Services;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-641 (and the generic inputs of SCRUM-782): the permission matrix is a form with a checkbox-matrix field; its cells are loaded by a read operation and saved by one operation, the rules stay in the permission service.</summary>
public sealed class PermissionMatrixDefinitionsTests
{
    private static readonly OperationCatalog Operations = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly);
    private static readonly string[] Admin = ["SystemAdmin"];

    private sealed class Access : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class Permissions : IPermissionService
    {
        public string? SavedRole;
        public IReadOnlyCollection<string> Rights = [];
        public IReadOnlySet<string> Saved = new HashSet<string>();
        public Task<bool> HasPermissionAsync(IEnumerable<string> userRoles, string moduleName, string action) => Task.FromResult(true);
        public Task<IReadOnlyList<string>> HeldAsync(string roleName, IReadOnlyCollection<string> rights)
            => Task.FromResult<IReadOnlyList<string>>(roleName == "Engineer" ? ["WorkOrder.Edit", "WorkOrder.View"] : ["Task.View"]);
        public Task<bool> SetAsync(string roleName, IReadOnlyCollection<string> rights, IReadOnlySet<string> held) { (SavedRole, Rights, Saved) = (roleName, rights, held); return Task.FromResult(true); }
    }

    private static (IServiceScopeFactory Scopes, Permissions Permissions) Setup()
    {
        var permissions = new Permissions();
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory("pm-" + Guid.NewGuid())).AddSingleton<IDefinitionAccess>(new Access())
            .AddSingleton<IPermissionService>(permissions).AddScoped<IPermissionMatrixPageService, PermissionMatrixPageService>()
            .AddSingleton<IDefinitionStore>(new PEMS.Tests.TestSupport.StubDefinitionStore(new PublishedDefinition("module", "admin", "core", 1, PEMS.Tests.TestSupport.ShippedDefinitions.Payload("module", "admin").ToJsonString(), "h"))).AddSingleton(Operations).BuildServiceProvider();
        return (sp.GetRequiredService<IServiceScopeFactory>(), permissions);
    }

    private static JsonObject Params(string action) => (JsonObject)PEMS.Tests.TestSupport.ShippedDefinitions.Load("action", action)!["payload"]!["parameters"]!.AsObject();

    [Fact]
    public async Task The_form_loads_the_cells_of_the_role_and_saving_sets_every_module_of_the_matrix()
    {
        var (scopes, permissions) = Setup();
        var loaded = await new FormLoader(new OperationReader(scopes, Operations)).LoadAsync(Params("permission-matrix-edit"), "Engineer", Admin, CancellationToken.None);
        Assert.Equal("WorkOrder|View,WorkOrder|Edit", loaded!["cells"]);

        var done = await new OperationInvokeAction(scopes, Operations).ExecuteAsync(new ActionInvocation(
            new Dictionary<string, string?> { ["id"] = "Engineer", ["cells"] = "WorkOrder|View,WorkOrder|Approve,Nope|View,Task|Bad" }, "en", Admin, "hamid", Params("permission-matrix-edit")), CancellationToken.None);
        Assert.True(done.Ok, done.FormError?.ToString());
        Assert.Equal("Engineer", permissions.SavedRole);
        string[] Kept() => permissions.Rights.Where(permissions.Saved.Contains).ToArray();
        Assert.Equal(["WorkOrder.View", "WorkOrder.Approve"], Kept());
        Assert.DoesNotContain(permissions.Rights, r => r.StartsWith("Nope.", StringComparison.Ordinal));   // only the modules of the matrix can be saved
        Assert.Contains("Task.View", permissions.Rights);                                                  // a cell that is not ticked is cleared
        Assert.Equal(0, permissions.Rights.Count % PEMS.Domain.Entities.Permission.Standard.Count);

        var refused = await new OperationInvokeAction(scopes, Operations).ExecuteAsync(new ActionInvocation(
            new Dictionary<string, string?> { ["id"] = "Engineer", ["cells"] = "" }, "en", ["Planner"], "x", Params("permission-matrix-edit")), CancellationToken.None);
        Assert.False(refused.Ok);                                                         // administrators only
    }

    /// <summary>SCRUM-1491: the page reads and saves the grants, which decide; a cleared box stays off and the other rights of the role are not touched.</summary>
    [Fact]
    public async Task The_matrix_reads_and_saves_the_rights_that_decide()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("pm-grants-" + Guid.NewGuid());
        await StoredRights.SetAsync(db, "Engineer", held: true, "WorkOrder.View", "WorkOrder.Edit", "WorkOrder.FinalApprove");
        var access = new PEMS.Persistence.Services.AccessControlService(db);
        var permissions = new PEMS.Persistence.Services.PermissionService(db, access);
        var page = new PermissionMatrixPageService(permissions, new StubDefinitionStore(new PublishedDefinition("module", "admin", "core", 1, ShippedDefinitions.Payload("module", "admin").ToJsonString(), "h")));
        Assert.Equal("WorkOrder|View,WorkOrder|Edit", Assert.Single(await page.CellsOfRoleAsync("Engineer")).Cells);

        await page.SetRoleAsync("Engineer", "WorkOrder|View,WorkOrder|Create");

        Assert.Equal("WorkOrder|View,WorkOrder|Create", Assert.Single(await page.CellsOfRoleAsync("Engineer")).Cells);
        Assert.Equal(["Create", "FinalApprove", "View"], await StoredRights.HeldAsync(db, "Engineer", "WorkOrder"));
        Assert.Contains(await StoredRights.RowsAsync(db, "WorkOrder"), r => r is { Action: "Edit", Held: false });
        Assert.False(await permissions.HasPermissionAsync(["Engineer"], "WorkOrder", "Edit"));
        Assert.False((await page.SetRoleAsync("Nobody", "WorkOrder|View")).Success);   // never "saved" for a role that is not there
    }

    [Fact]
    public void The_shipped_form_has_a_matrix_field_over_the_modules_and_the_ten_actions()
    {
        var form = PEMS.Tests.TestSupport.ShippedDefinitions.Load("form", "permission-matrix-edit")!["payload"]!;
        var field = form["fields"]![0]!;
        Assert.Equal("checkboxMatrix", (string)field["kind"]!);
        Assert.Equal("permission-matrix-modules", (string)field["optionsFrom"]!);
        Assert.Equal(10, field["columns"]!.AsArray().Count);
        // SCRUM-932: the baseline row and column toggles and the module filter
        Assert.True((bool)field["rowToggles"]!); Assert.True((bool)field["columnToggles"]!); Assert.True((bool)field["rowFilter"]!);
    }

    [Fact]
    public void The_role_list_counts_the_modules_a_role_may_view()
    {
        string Read(string kind, string key) => PEMS.Tests.TestSupport.ShippedDefinitions.Text(kind, key);   // SCRUM-1313: its own file or its container
        var count = JsonNode.Parse(Read("data-source", "permission-matrix-roles"))!["payload"]!["parameters"]!["counts"]![0]!;
        Assert.Equal(("configuredModules", "core.role-permission-grant", "role"), ((string)count["name"]!, (string)count["recordType"]!, (string)count["parent"]!));
        Assert.True((bool)count["where"]!["is-active"]!);
        Assert.Equal("View", (string)count["where"]!["permission.action"]!);
        Assert.Contains("\"key\": \"configuredModules\"", Read("page", "permission-matrix"));
    }
}
