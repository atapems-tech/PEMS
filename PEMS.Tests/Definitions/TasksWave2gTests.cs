using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Helpers;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2g, Task Manager): the generic inputs this wave added and the shipped definitions that use them. The permission-set <c>matrix</c> (the Task role seed that left
/// PermissionService), the module setting group <c>linkTargets</c> (the link switch that left WorkflowTaskLinks), the count of an <c>allRows</c> source (the overdue tasks of an employee). No database is needed except the in-memory one.
/// </summary>
public sealed class TasksWave2gTests
{
    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new PermissionSetKind().Validate(payload, new DefinitionLimits());

    private const string Matrix = """{ "module": "Task", "matrix": [ { "role": "Viewer", "module": "Task", "create": true, "edit": true } ] }""";

    [Fact]
    public void A_matrix_alone_makes_a_valid_set_and_a_wrong_row_is_refused()
    {
        Assert.Empty(Check(Matrix));
        Assert.Contains(Check(Matrix.Replace("\"create\": true", "\"create\": \"yes\"", StringComparison.Ordinal)), e => e.Pointer == "/matrix/0/create" && e.Code == "wrong-type");
        Assert.Contains(Check(Matrix.Replace("\"create\"", "\"make\"", StringComparison.Ordinal)), e => e.Pointer == "/matrix/0/make" && e.Code == "unknown-property");
        Assert.Contains(Check(Matrix.Replace("\"role\": \"Viewer\", ", "", StringComparison.Ordinal)), e => e.Pointer == "/matrix/0/role" && e.Code == "required");
    }

    [Fact]
    public async Task The_shipped_task_defaults_give_each_role_without_a_task_row_create_and_edit_and_never_overwrite_one()
    {
        var db = PemsDbContextFactory.CreateInMemory("tasks-matrix-" + Guid.NewGuid());
        // an administrator already narrowed one role: its row must stay as it is
        db.RolePermissions.Add(new PEMS.Domain.Entities.RolePermission { RoleName = "Viewer", ModuleName = "Task", CanView = true, CanCreate = false, CanEdit = false });
        await db.SaveChangesAsync();

        await ShippedPermissionSets.ApplyAsync(db, "task-defaults");

        var rows = await db.RolePermissions.Where(r => r.ModuleName == "Task").ToListAsync();
        Assert.Equal(8, rows.Count);   // the eight roles of the old C# seed (one of them already had its row)
        var viewer = rows.Single(r => r.RoleName == "Viewer");
        Assert.False(viewer.CanCreate);
        Assert.False(viewer.CanEdit);
        foreach (var row in rows.Where(r => r.RoleName != "Viewer")) Assert.True(row.CanView && row.CanCreate && row.CanEdit && !row.CanDelete && !row.CanApprove, row.RoleName);

        await ShippedPermissionSets.ApplyAsync(db, "task-defaults");   // a second run adds nothing
        Assert.Equal(8, await db.RolePermissions.CountAsync(r => r.ModuleName == "Task"));
    }

    private static PublishedDefinition Module(string key, string settings)
        => new("module", key, "core", 1, $$"""{ "settings": {{settings}} }""", "h");

    [Fact]
    public async Task Link_targets_of_all_modules_merge_in_key_order_and_the_first_module_wins()
    {
        var store = new StubDefinitionStore(
            Module("b", """{ "linkTargets": { "Permit": "/Other/{id}", "Contract": "/Contract/Details/{id}" } }"""),
            Module("a", """{ "linkTargets": { "Permit": "/Permit/Details/{id}" } }"""),
            Module("c", """{ "context": {} }"""));
        var map = await ModuleSettings.MapAsync(store, ModuleSettings.LinkTargets);
        Assert.Equal(2, map.Count);
        Assert.Equal("/Permit/Details/{id}", map["Permit"]);
        Assert.Equal("/Contract/Details/{id}", map["Contract"]);
    }

    [Fact]
    public void A_task_opens_its_record_by_the_shipped_targets_a_model_key_or_nothing()
    {
        var targets = ShippedDefinitions.Payload("module", "core")["settings"]!["linkTargets"]!.AsObject().ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());
        Assert.Equal(9, targets.Count);   // SCRUM-1399: the flows beside a record; a flow of a model opens the page of its model
        Assert.Equal("/Permit/Details/7", WorkflowTaskLinks.TryGetPath("permits.permit", 7, targets, "permits.permit-approval"));
        Assert.Null(WorkflowTaskLinks.TryGetPath("permits.permit", 7, targets, "permits.unknown"));
        Assert.Null(WorkflowTaskLinks.TryGetPath("permits.permit", 0, targets, "permits.permit-approval"));
        Assert.Null(WorkflowTaskLinks.TryGetPath("permits.permit", 7, null, "permits.permit-approval"));
        foreach (var address in targets.Values) Assert.Equal(1, address.Split("{id}").Length - 1);
    }

    [Fact]
    public void The_shipped_overdue_count_is_unscoped_but_bound_by_the_employee_and_needs_the_task_permission()
    {
        var source = ShippedDefinitions.Payload("data-source", "task-overdue-count");
        Assert.Equal("Task.View", source["permission"]!.GetValue<string>());   // a signed-in user without it cannot ask another employee's count
        var parameters = source["parameters"]!.AsObject();
        Assert.True(parameters["allRows"]!.GetValue<bool>());
        Assert.Equal("param:employee", parameters["where"]!["assigned-to"]!.GetValue<string>());
        var errors = new List<DefinitionFieldError>();
        RecordAccess.CheckAllRows(parameters, errors);
        Assert.Empty(errors);
    }
}
