using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch B; P17): a flow whose statuses and transitions are rows of a scope, proved on an in-memory model: the flow of a scope from its rows, the allowed and the
/// missing transition, an inactive target, the mirror, onFinal / onReopen, and a flow without <c>rows</c> that parses as before.
/// </summary>
public sealed class FlowRowsWave2Tests
{
    private const string Flow = """
        { "slug": "item", "model": "item",
          "rows": { "scope": "work-space",
                    "statuses": { "model": "wq.status", "match": { "work-space": "work-space" }, "title": "name", "active": "is-active", "order": "sort-order",
                                  "initial": { "category": "ToDo" }, "final": { "category": "Done" } },
                    "transitions": { "model": "wq.transition", "match": { "work-space": "work-space" }, "from": "from-status", "to": "to-status" },
                    "field": "work-item-status",
                    "mirror": { "field": "status", "by": "category", "values": { "ToDo": "pending", "InProgress": "in-progress", "Done": "completed" } },
                    "onFinal": [ { "kind": "set-field", "field": "completed-date", "value": "now()" } ], "onReopen": [ { "kind": "set-field", "field": "completed-date", "value": null } ],
                    "gate": "transition" },
          "statuses": [ { "slug": "pending", "title": { "fa": "در انتظار", "en": "Pending" }, "initial": true }, { "slug": "in-progress", "title": { "fa": "در جریان", "en": "In progress" } },
                        { "slug": "completed", "title": { "fa": "انجام‌شده", "en": "Completed" }, "final": true } ],
          "transitions": [ { "slug": "start", "title": { "fa": "شروع", "en": "Start" }, "from": ["pending"], "to": "in-progress" },
                           { "slug": "finish", "title": { "fa": "پایان", "en": "Finish" }, "from": ["in-progress"], "to": "completed" } ] }
        """;

    private const string Item = """
        { "fields": [ { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
                      { "slug": "work-space", "type": "lookup", "target": "wq.space", "title": { "fa": "فضا", "en": "Space" } },
                      { "slug": "work-item-status", "type": "lookup", "target": "wq.status", "title": { "fa": "وضعیت کار", "en": "Work status" } },
                      { "slug": "status", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } },
                      { "slug": "completed-date", "type": "datetime", "title": { "fa": "پایان", "en": "Completed" } } ] }
        """;

    private static ModelFlow Parsed() => ModelFlow.Parse("wq.item", Flow)!;
    private static JsonObject Rows() => Parsed().Rows!;
    private static FlowStatusRow Status(int id, string name, string category, bool active = true)
        => new(id, name, active, new Dictionary<string, object?> { ["name"] = name, ["category"] = category, ["is-active"] = active });
    private static readonly FlowStatusRow[] Statuses = [Status(11, "To do", "ToDo"), Status(12, "Doing", "InProgress"), Status(13, "Review", "InProgress", active: false), Status(14, "Done", "Done")];
    private static ModelFlow Scoped() => ModelFlowRows.Build(Parsed(), Rows(), Statuses, [(11, 12), (12, 14), (12, 13), (14, 12), (12, 99), (11, 11)]);

    [Fact]
    public void The_flow_checks_its_rows_part_and_a_record_without_a_scope_keeps_the_fixed_statuses()
    {
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(Flow)!.AsObject()));
        var flow = Parsed();
        Assert.NotNull(flow.Rows);
        Assert.False(flow.Resolved);
        Assert.Equal(["pending", "in-progress", "completed"], flow.Statuses.Select(s => s.Slug));
        // no scope: the fixed part
        Assert.Null(ModelFlowRows.Of(flow, new Dictionary<string, object?> { ["work-space"] = null }));
        Assert.Null(ModelFlowRows.Of(flow, new Dictionary<string, object?>()));
        Assert.NotNull(ModelFlowRows.Of(flow, new Dictionary<string, object?> { ["work-space"] = 3 }));
        // a flow without rows parses and reads as before
        var plain = JsonNode.Parse(Flow)!.AsObject();
        plain.Remove("rows");
        var old = ModelFlow.Parse("wq.item", plain.ToJsonString())!;
        Assert.Null(old.Rows);
        Assert.Null(ModelFlowRows.Of(old, new Dictionary<string, object?> { ["work-space"] = 3 }));
        Assert.Equal(flow.Statuses.Select(x => (x.Slug, x.En, x.Fa, x.Initial, x.Final)), old.Statuses.Select(x => (x.Slug, x.En, x.Fa, x.Initial, x.Final)));
        Assert.Equal(flow.Transitions.Select(t => t.Slug), old.Transitions.Select(t => t.Slug));
    }

    [Theory]
    [InlineData("scope", "\"Work Space\"", "/rows/scope")]
    [InlineData("statuses", "{ \"model\": \"wq.status\" }", "/rows/statuses/match")]
    [InlineData("transitions", "{ \"model\": \"wq.transition\", \"match\": { \"a\": \"b\" }, \"from\": \"f\" }", "/rows/transitions/to")]
    [InlineData("mirror", "{ \"field\": \"status\", \"by\": \"category\" }", "/rows/mirror")]
    [InlineData("onFinal", "[ { \"kind\": \"notify\" } ]", "/rows/onFinal")]
    [InlineData("gate", "7", "/rows/gate")]
    [InlineData("extra", "true", "/rows/extra")]
    public void A_wrong_rows_part_is_refused_at_its_pointer(string property, string value, string pointer)
    {
        var root = JsonNode.Parse(Flow)!.AsObject();
        root["rows"]![property] = JsonNode.Parse(value);
        Assert.Contains(pointer, SlugWorkflowShape.Validate(root).Select(e => e.Pointer));
    }

    [Fact]
    public void A_flow_with_rows_has_no_timer_and_no_vote()
    {
        var root = JsonNode.Parse(Flow)!.AsObject();
        root["timers"] = new JsonArray();
        root["statuses"]![0]!["responsible"] = new JsonObject { ["kind"] = "requester-manager" };
        var pointers = SlugWorkflowShape.Validate(root).Select(e => e.Pointer).ToList();
        Assert.Contains("/timers", pointers);
        Assert.Contains("/statuses/0/responsible", pointers);
    }

    [Fact]
    public void The_flow_of_a_scope_is_built_from_its_rows()
    {
        var flow = Scoped();
        Assert.True(flow.Resolved);
        Assert.Equal(["s11", "s12", "s13", "s14"], flow.Statuses.Select(s => s.Slug));
        Assert.Equal("s11", flow.Initial!.Slug);
        Assert.Equal("Doing", flow.Status("s12")!.Title("fa"));
        Assert.True(flow.Status("s14")!.Final);
        Assert.True(flow.Status("s13")!.Retired);
        // a pair with an unknown status or with itself is no transition
        Assert.Equal(["s11-s12", "s12-s14", "s12-s13", "s14-s12"], flow.Transitions.Select(t => t.Slug));
        Assert.Equal("Done", flow.Transitions[1].Title("en"));   // a step is titled as its target
        // allowed: the transition row exists and the target is active; a missing row and an inactive target are not offered
        Assert.Equal(["s12-s14"], flow.Leaving("s12").Select(t => t.Slug));
        Assert.NotNull(flow.Leaving("s11", "s11-s12"));
        Assert.Null(flow.Leaving("s11", "s11-s14"));   // no transition row
        Assert.Null(flow.Leaving("s12", "s12-s13"));   // inactive target
        // the status a record is in: its stored row, else the initial one
        Assert.Equal("s12", ModelFlowRows.Current(flow, Rows(), new Dictionary<string, object?> { ["work-item-status"] = 12 }));
        Assert.Equal("s11", ModelFlowRows.Current(flow, Rows(), new Dictionary<string, object?> { ["work-item-status"] = null }));
        Assert.Equal(12, ModelFlowRows.StatusId("s12"));
        Assert.Equal(12, ModelFlowRows.StatusId("12"));
        Assert.Null(ModelFlowRows.StatusId("start"));
        // the initial status is the first ACTIVE row of the category
        var noActive = ModelFlowRows.Build(Parsed(), Rows(), [Status(21, "Old", "ToDo", active: false), Status(22, "New", "ToDo"), Status(23, "Doing", "InProgress")], []);
        Assert.Equal("s22", noActive.Statuses.Single(s => s.Initial).Slug);
        Assert.DoesNotContain(ModelFlowRows.Build(Parsed(), Rows(), [Status(23, "Doing", "InProgress")], []).Statuses, s => s.Initial);
    }

    [Fact]
    public void A_move_writes_the_status_row_the_mirror_and_the_final_or_reopen_fields()
    {
        var type = ModelRecords.Parse("wq", "item", Item);
        var flow = Scoped();
        var start = ModelFlowRows.Changes(type, Rows(), flow, Statuses[0], Statuses[1], "sara")!;
        Assert.Equal(12, start["work-item-status"]);
        Assert.Equal("in-progress", start["status"]);
        Assert.False(start.ContainsKey("completed-date"));
        var close = ModelFlowRows.Changes(type, Rows(), flow, Statuses[1], Statuses[3], "sara")!;
        Assert.Equal(14, close["work-item-status"]);
        Assert.Equal("completed", close["status"]);
        Assert.IsType<DateTime>(close["completed-date"]);
        var reopen = ModelFlowRows.Changes(type, Rows(), flow, Statuses[3], Statuses[1], "sara")!;
        Assert.Equal("in-progress", reopen["status"]);
        Assert.True(reopen.ContainsKey("completed-date"));
        Assert.Null(reopen["completed-date"]);
        // a category without a mirror value leaves the text as it is
        var other = ModelFlowRows.Changes(type, Rows(), flow, Statuses[0], Status(15, "Parked", "OnHold"), "sara")!;
        Assert.False(other.ContainsKey("status"));
        // a create (no status before) in the initial row
        Assert.Equal("pending", ModelFlowRows.Changes(type, Rows(), flow, null, Statuses[0], "sara")!["status"]);
        // a field the model does not have: not set up
        var wrong = Rows(); wrong["field"] = "nothing";
        Assert.Null(ModelFlowRows.Changes(type, wrong, flow, Statuses[0], Statuses[1], "sara"));
    }

    [Fact]
    public void The_rows_of_a_scope_are_read_by_the_records_scope_value()
    {
        var status = ModelRecords.Parse("wq", "status", """
            { "fields": [ { "slug": "work-space", "type": "lookup", "target": "wq.space", "title": { "fa": "فضا", "en": "Space" } }, { "slug": "name", "type": "text", "title": { "fa": "نام", "en": "Name" } },
                          { "slug": "sort-order", "type": "number", "title": { "fa": "ترتیب", "en": "Order" } }, { "slug": "category", "type": "text", "title": { "fa": "دسته", "en": "Category" } } ] }
            """);
        var record = new Dictionary<string, object?> { ["work-space"] = 3 };
        var (sql, parameters) = ModelFlowRows.ScopeSql(status, JsonNode.Parse("""{ "work-space": "work-space" }""")!.AsObject(), record, ["name", "category"], "sort-order")!.Value;
        Assert.Equal("SELECT [id], [name], [category] FROM [wq].[status] WHERE [work-space] = @p0 ORDER BY [sort-order], [id];", sql);
        Assert.Equal(new object?[] { 3 }, parameters);
        Assert.Null(ModelFlowRows.ScopeSql(status, JsonNode.Parse("""{ "work-space": "work-space" }""")!.AsObject(), new Dictionary<string, object?>(), ["name"], null));   // no scope value
        Assert.Null(ModelFlowRows.ScopeSql(status, JsonNode.Parse("""{ "work-space": "work-space" }""")!.AsObject(), record, ["nothing"], null));
    }
}
