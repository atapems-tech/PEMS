using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: every active task of a meeting is listed and a task is added to a meeting without Task.Create; the count of one's own open tasks needs no Task.View.
/// The input behind it is <c>allRows</c> of a record source, refused without a bound where.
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
        Assert.Empty(Checked("""{ "model": "x.y" }"""));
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
    public void The_count_of_the_own_tasks_and_a_task_of_a_meeting_need_no_task_right()
    {
        var count = ShippedDefinitions.Payload("data-source", "task-open-count");
        Assert.Null(count["permission"]);   // the user's own tasks
        Assert.True(count["parameters"]!["allRows"]!.GetValue<bool>());
        Assert.Empty(Checked(count["parameters"]!.ToJsonString()));
        var add = ShippedDefinitions.Payload("action", "task-add-meeting-item");
        var create = add["parameters"]!["steps"]![0]!["parameters"]!.AsObject();
        Assert.Null(create["gate"]);                                                  // no Task.Create gate
        Assert.Equal("Meeting", create["defaults"]!["related-type"]!.GetValue<string>());   // fixed: a caller cannot name another type
        Assert.DoesNotContain(create["map"]!.AsObject(), m => m.Value!.GetValue<string>() == "related-type");
        Assert.Single(add["parameters"]!["steps"]!.AsArray());                          // no watcher rows: they need Task.Edit
        // the personal task form keeps its gate
        Assert.Equal("create-personal", ShippedDefinitions.Payload("action", "task-create")["parameters"]!["steps"]![0]!["parameters"]!["gate"]!.GetValue<string>());
    }
}
