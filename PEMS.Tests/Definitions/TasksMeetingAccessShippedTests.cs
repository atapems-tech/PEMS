using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2d): the meeting's action items and the open-task count keep the access they had before the Tasks service went: every active task related to the meeting is listed and a task can be
/// added to a meeting without Task.Create; the count of one's own open tasks needs no Task.View. The input behind it is <c>allRows</c> of a record source, which is refused without a bound where.
/// </summary>
public sealed class TasksMeetingAccessShippedTests
{
    private static List<DefinitionFieldError> Checked(string parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordAccess.CheckAllRows(JsonNode.Parse(parameters)!.AsObject(), errors);
        return errors;
    }

    [Fact]
    public void All_rows_needs_a_where_bound_by_a_parameter_or_the_user_so_it_never_reads_a_whole_model()
    {
        Assert.Empty(Checked("""{ "recordType": "x.y" }"""));
        Assert.Empty(Checked("""{ "allRows": false }"""));
        Assert.Empty(Checked("""{ "allRows": true, "where": { "related-id": "param:relatedId" } }"""));
        Assert.Empty(Checked("""{ "allRows": true, "where": { "assigned-to": "$userEmployee", "is-active": true } }"""));
        Assert.NotEmpty(Checked("""{ "allRows": true }"""));
        Assert.NotEmpty(Checked("""{ "allRows": true, "where": { "is-active": true } }"""));
        Assert.NotEmpty(Checked("""{ "allRows": "yes" }"""));
        Assert.True(RecordAccess.AllRows(new Dictionary<string, string?> { ["allRows"] = "true" }));
        Assert.False(RecordAccess.AllRows(new Dictionary<string, string?>()));
        Assert.False(RecordAccess.AllRows(new Dictionary<string, string?> { ["allRows"] = "false" }));
    }

    [Fact]
    public void The_shipped_meeting_list_count_and_add_action_read_and_write_as_the_service_did()
    {
        foreach (var key in new[] { "task-related-items", "task-open-count" })
        {
            var source = ShippedDefinitions.Payload("data-source", key);
            Assert.Null(source["permission"]);   // no permission, as before
            Assert.True(source["parameters"]!["allRows"]!.GetValue<bool>());
            Assert.Empty(Checked(source["parameters"]!.ToJsonString()));
        }
        var add = ShippedDefinitions.Payload("action", "task-add-meeting-item");
        var create = add["parameters"]!["steps"]![0]!["parameters"]!.AsObject();
        Assert.Null(create["gate"]);                                                  // no Task.Create gate, as before
        Assert.Equal("Meeting", create["defaults"]!["related-type"]!.GetValue<string>());   // fixed: a caller cannot name another type
        Assert.DoesNotContain(create["map"]!.AsObject(), m => m.Value!.GetValue<string>() == "related-type");
        Assert.Single(add["parameters"]!["steps"]!.AsArray());                          // no watcher rows (they need Task.Edit; the service wrote none)
        // the personal task form keeps its gate
        Assert.Equal("create-personal", ShippedDefinitions.Payload("action", "task-create")["parameters"]!["steps"]![0]!["parameters"]!["gate"]!.GetValue<string>());
    }
}
