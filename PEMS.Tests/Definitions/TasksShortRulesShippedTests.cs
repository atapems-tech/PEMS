using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1468: the fields a task model must have filled, archive and restore set the state asked for, and an attendee has a name.</summary>
public sealed class TasksShortRulesShippedTests
{
    private static JsonObject Model(string key) => ShippedDefinitions.ContainerPayload("model", key);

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
    [InlineData("7", null, false)]
    [InlineData(null, "Guest", false)]
    [InlineData(null, " ", true)]
    [InlineData(null, null, true)]
    public void An_attendee_is_an_employee_or_a_named_guest(string? employee, string? guest, bool refused)
    {
        var deny = ShippedDefinitions.Payload("action", "meeting-add-attendee")["parameters"]!["deny"];
        var values = new Dictionary<string, string?> { ["employee"] = employee, ["external-name"] = guest };
        Assert.Equal(refused, EntityJson.Denied(deny, null, values, "sara", []) is not null);
    }
}
