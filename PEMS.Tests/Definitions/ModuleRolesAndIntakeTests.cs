using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2 final, task A): code outside the engines names a role and the module's <c>settings.roles</c> name the key (record type, source or action), the intake file's VDR record is made by the
/// shipped action, and the inspection work request is the existing work request operation with its texts from the row (the function MeetingInspection is deleted). Light: definitions only.
/// </summary>
public sealed class ModuleRolesAndIntakeTests
{
    private static IDefinitionStore Store(params string[] modules) => new StubDefinitionStore(modules.Select(m => new PublishedDefinition("module", m, "core", 1, ShippedDefinitions.Payload("module", m).ToJsonString(), "h")).ToArray());

    [Theory]
    [InlineData("vendor-document", "vdr.item")]
    [InlineData("vendor-submission", "vdr.submission")]
    [InlineData("intake-create-vdr", "vdr-intake-create")]
    [InlineData("overdue-work-count", "task-overdue-count")]
    public async Task A_role_is_answered_by_the_module_that_ships_it(string role, string key)
        => Assert.Equal(key, await ModuleSettings.RoleAsync(Store("vdr", "tasks"), role));

    [Fact]
    public async Task A_role_no_module_ships_is_refused_and_a_switched_off_module_ships_none()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => ModuleSettings.RoleAsync(Store("vdr"), "overdue-work-count"));
        Assert.False(await ModuleSettings.HasRoleAsync(Store("tasks"), "intake-create-mdr"));
        Assert.True(await ModuleSettings.HasRoleAsync(Store("vdr"), "intake-create-vdr"));
    }

    [Theory]
    [InlineData("""{ "roles": { "vendor-document": "vdr.item" } }""", true)]
    [InlineData("""{ "roles": { "Bad Name": "vdr.item" } }""", false)]
    [InlineData("""{ "roles": { "vendor-document": "VDR Item" } }""", false)]
    [InlineData("""{ "roles": [ "vdr.item" ] }""", false)]
    public void The_roles_group_is_checked_by_the_module_kind(string settings, bool valid)
    {
        var payload = JsonNode.Parse("{ \"enabled\": true, \"settings\": " + settings + " }")!.ToJsonString();
        Assert.Equal(valid, new ModuleDefinitionKind().Validate(payload, new DefinitionLimits()).Count == 0);
    }

    [Fact]
    public void The_modules_that_ship_roles_validate()
    {
        foreach (var module in new[] { "vdr", "tasks" })
            Assert.Empty(new ModuleDefinitionKind().Validate(ShippedDefinitions.Payload("module", module).ToJsonString(), new DefinitionLimits()));
    }

    [Fact]
    public void The_intake_action_carries_the_area_of_the_file_to_the_item()
    {
        var step = ShippedDefinitions.Payload("action", "vdr-intake-create")["parameters"]!["steps"]![0]!;
        Assert.Equal("area", (string?)step["parameters"]!["map"]!["area"]);
        Assert.Equal("field:area", (string?)step["values"]!["area"]);
        var defaults = step["parameters"]!["defaults"]!;   // the not-null columns the old service filled (found on a running main)
        Assert.Equal(0, (int?)defaults["sequence-no"]);
        Assert.False((bool?)defaults["multi-discipline"]);
    }

    [Fact]
    public void The_inspection_work_request_is_a_record_create_of_the_work_request_model_with_the_texts_of_the_row_and_no_function_of_its_own()
    {
        var payload = ShippedDefinitions.Payload("action", "inspection-raise-work-request");
        var parameters = payload["parameters"]!;
        Assert.Equal("record.create", (string?)payload["handler"]);   // SCRUM-1250 (wave 3): the record engine, no longer WorkRequestPage.Create
        Assert.Equal("work.work-request", (string?)parameters["recordType"]);
        Assert.Equal("High", (string?)parameters["defaults"]!["requested-priority"]);
        Assert.Equal("reported-condition", (string?)parameters["map"]!["reportedCondition"]);
        foreach (var screen in new[] { "core.inspections", "core.equipment-passport" })
        {
            var text = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", screen + ".json"));
            Assert.Contains("Inspection Alert - {raw.inspectionType} - Equipment #{raw.equipmentId}", text);
            Assert.Contains("\"reportedCondition\": \"Inspection {raw.inspectionType} on", text);   // the reported condition is the same text as the description
        }
    }
}
