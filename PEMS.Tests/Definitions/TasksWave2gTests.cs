using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Helpers;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2g, Task Manager): the generic inputs this wave added and the shipped definitions that use them. The permission-set <c>resources</c> (the Task rights of the roles), the module setting group <c>linkTargets</c> (the link switch that left WorkflowTaskLinks). No database is needed except the in-memory one.
/// </summary>
public sealed class TasksWave2gTests
{
    [Fact]
    public async Task The_shipped_task_defaults_let_each_role_create_and_edit_and_never_give_back_what_was_switched_off()
    {
        var db = PemsDbContextFactory.CreateInMemory("tasks-rights-" + Guid.NewGuid());
        await StoredRights.SetAsync(db, "Viewer", held: false, "Task.Create", "Task.Edit");   // an administrator already narrowed one role

        for (var start = 0; start < 2; start++) await ShippedPermissionSets.ApplyAsync(db, BaseRoles.Set, "task-defaults");   // a second run adds nothing

        var rows = await StoredRights.RowsAsync(db, "Task");
        Assert.Equal(8 * 3, rows.Count);
        Assert.Equal(["View"], await StoredRights.HeldAsync(db, "Viewer", "Task"));
        foreach (var role in rows.Select(r => r.Role).Distinct().Where(r => r != "Viewer"))
            Assert.Equal(["Create", "Edit", "View"], await StoredRights.HeldAsync(db, role, "Task"));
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
        var targets = ShippedDefinitions.Settings("linkTargets").ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());
        Assert.Equal(8, targets.Count);   // SCRUM-1399: the flows beside a record; a flow of a model opens the page of its model
        Assert.Equal("/p/permit-details?id=7", WorkflowTaskLinks.TryGetPath("permits.permit", 7, targets, "permits.permit-approval"));
        Assert.Null(WorkflowTaskLinks.TryGetPath("permits.permit", 7, targets, "permits.unknown"));
        Assert.Null(WorkflowTaskLinks.TryGetPath("permits.permit", 0, targets, "permits.permit-approval"));
        Assert.Null(WorkflowTaskLinks.TryGetPath("permits.permit", 7, null, "permits.permit-approval"));
        foreach (var address in targets.Values) Assert.Equal(1, address.Split("{id}").Length - 1);
    }
}
