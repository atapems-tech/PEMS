using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1468: the rules of the task models stand once, in the model; archive and restore set the state asked for, one task at a time and for many.</summary>
public sealed class TasksShortRulesShippedTests
{
    private static JsonObject Model(string key) => ShippedDefinitions.ContainerPayload("model", key);

    [Theory]
    [InlineData("tasks.sprint", "Start date must not be after the end/due date.", "tm-create-sprint", "tm-update-sprint")]
    [InlineData("tasks.status", "Invalid status category.", "tm-add-status", "tm-edit-status")]
    [InlineData("tasks.member", "Invalid role.", "tm-add-member", "tm-set-member")]
    public void A_rule_of_every_save_stands_in_the_model_and_in_no_form(string model, string message, params string[] forms)
    {
        Assert.Single(Model(model)["rules"]!["validation"]!.AsArray(), r => (string?)r!["message"]!["en"] == message);
        foreach (var form in forms) Assert.DoesNotContain(message, ShippedDefinitions.Payload("action", form).ToJsonString());
    }

    [Theory]
    [InlineData("tasks.status", "name")]
    [InlineData("tasks.status", "category")]
    [InlineData("tasks.type", "name")]
    [InlineData("tasks.work-space", "name")]
    [InlineData("tasks.member", "role")]
    [InlineData("tasks.sprint", "name")]
    public void A_field_that_must_be_filled_says_so_itself(string model, string field)
        => Assert.True((bool?)Model(model)["fields"]!.AsArray().Single(f => (string?)f!["slug"] == field)!["required"]);

    [Theory]
    [InlineData("true", "true", true)]     // an active task is archived
    [InlineData("false", "true", false)]   // an archived one stays archived
    [InlineData("false", "false", true)]   // and comes back only when that is asked for
    [InlineData("true", "false", false)]
    [InlineData("true", null, true)]       // nothing said: archive
    public void Archive_sets_the_state_asked_for(string active, string? archived, bool turns)
    {
        var step = ShippedDefinitions.Payload("action", "tm-archive")["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["handler"] == "record.toggle")!;
        Assert.Equal(turns, StepsAction.Runs((string?)step["when"], new Dictionary<string, string?> { ["archived"] = archived }, new Dictionary<string, string?> { ["task.is-active"] = active }));
    }

    [Theory]
    [InlineData("archive", "tm-archive", "archived")]
    [InlineData("assign", "tm-assign", "assigneeEmployeeId")]
    [InlineData("sprint", "tm-set-sprint", "sprintId")]
    [InlineData("status", "tm-bulk-move", "status")]
    public void A_form_for_many_tasks_runs_its_own_action_with_the_value_chosen(string choice, string action, string takes)
    {
        foreach (var form in new[] { "tm-bulk-", "tm-all-bulk-" })
        {
            var step = ShippedDefinitions.Payload("action", form + choice)["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["handler"] == "record.bulk")!;
            var bulk = step["parameters"] ?? step;
            Assert.Equal((choice, action), bulk["actions"]!.AsObject().Select(a => (a.Key, (string?)a.Value)).Single());
            Assert.Equal((takes, "value"), bulk["pass"]!.AsObject().Select(a => (a.Key, (string?)a.Value)).Single());
        }
    }
}
