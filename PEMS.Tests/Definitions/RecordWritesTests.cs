using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A5 of SCRUM-1250): the record write pipeline in one place (<see cref="RecordWrites"/>). The step plans pin the order record.create and record.update ran in before the move,
/// with <c>deny</c> where it sat; the runs follow the plans step by step. The existing record-type tests (RecordRulesTests, RecordRollupTests, RecordComputeNumberingTests, RecordCreateFromTests,
/// ModelEnginesTests) are the parity proof and stay as they are. Synthetic data only.
/// </summary>
public sealed class RecordWritesTests
{
    private const string Ticket = """
        { "titleField": "code",
          "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "required": true, "numbering": "TK-{seq:4}", "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "subject", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "priority", "type": "number", "required": true, "title": { "fa": "اولویت", "en": "Priority" } } ] }
        """;

    private static RecordType Type() => ModelRecords.Parse("desk", "ticket", Ticket);

    private static readonly JsonObject Parameters = new()
    {
        ["map"] = new JsonObject { ["subject"] = "subject", ["priority"] = "priority" },
        ["deny"] = new JsonArray(new JsonObject { ["when"] = "values.subject == 'blocked'", ["message"] = new JsonObject { ["fa"] = "مسدود است.", ["en"] = "Blocked." } }),
    };

    [Fact]
    public void The_create_steps_run_in_the_engine_order()
    {
        Assert.Equal(["defaults", "initial-status", "compute", "required", "gate", "rules", "unique", "numbering", "insert", "history", "rollups"], RecordWrites.CreateSteps(Type(), hasFlow: true));   // A9: a numbered model's scheme and tokens
        Assert.Equal(["defaults", "initial-status", "compute", "required", "gate", "rules", "unique", "numbering", "insert", "rollups"], RecordWrites.CreateSteps(Type(), hasFlow: false));
    }

    [Fact]
    public void The_update_steps_run_in_the_engine_order()
        => Assert.Equal(["status-guard", "required-changed-only", "compute", "rules", "unique", "update", "rollups"], RecordWrites.UpdateSteps(Type()));

    [Fact]
    public void Deny_stays_where_it_sits_today()
    {
        var steps = RecordWrites.CreateSteps(Type(), hasFlow: false).ToList();
        // a post that lacks a required value and is denied: required runs first, so the required refusal is the answer
        var post = new Dictionary<string, string?> { ["subject"] = "blocked", ["priority"] = null };
        var row = new Dictionary<string, object?> { ["subject"] = "blocked", ["priority"] = null };
        var required = RecordWrites.CheckRequired(Type(), Parameters, row, onlyMapped: false);
        // EntityJson is internal (pitfall 25): reach its Denied(deny, row, values, user, roles) by reflection
        var denied = typeof(RecordWrites).Assembly.GetType("PEMS.Web.Definitions.EntityJson", throwOnError: true)!
            .GetMethod("Denied", [typeof(System.Text.Json.Nodes.JsonNode), typeof(IReadOnlyDictionary<string, object?>), typeof(IReadOnlyDictionary<string, string?>), typeof(string), typeof(IReadOnlyCollection<string>)])!
            .Invoke(null, [Parameters["deny"], null, post, "tester", new[] { "Tester" }]);
        Assert.NotNull(denied);
        Assert.Equal("priority", Assert.Single(required!.FieldErrors!).Key);
        Assert.True(steps.IndexOf("required") < steps.IndexOf("gate"));
        // a denied post that also breaks a rule: the gate runs before the rules, so the deny refusal is the answer
        Assert.True(steps.IndexOf("gate") < steps.IndexOf("rules"));
        Assert.True(steps.IndexOf("gate") < steps.IndexOf("unique"));
        // on update deny is the action's, on the current row before the values are applied: it is no step of the pipeline, so a value that does not fit is never reported first
        Assert.DoesNotContain("gate", RecordWrites.UpdateSteps(Type()));
    }

    [Fact]
    public void Update_checks_required_only_for_the_changed_fields()
    {
        // the stored row has no priority; an update that posts only the subject is saved, as before
        Assert.Null(RecordWrites.CheckRequired(Type(), Parameters, new Dictionary<string, object?> { ["subject"] = "Printer" }, onlyMapped: true));
        var emptied = RecordWrites.CheckRequired(Type(), Parameters, new Dictionary<string, object?> { ["subject"] = "" }, onlyMapped: true);
        Assert.Equal("subject", Assert.Single(emptied!.FieldErrors!).Key);
        // a create checks every required field
        Assert.NotNull(RecordWrites.CheckRequired(Type(), Parameters, new Dictionary<string, object?> { ["subject"] = "Printer" }, onlyMapped: false));
    }

    [Fact]
    public void Required_skips_numbered_and_rollup_fields()
    {
        var withRollup = Type();
        withRollup = withRollup with
        {
            Fields = [.. withRollup.Fields, new RecordField("lines", "number", null, false, 18, 2, true, false, null, null, null, null, null, null) { Rollup = new RecordRollup("desk.line", "ticket", "count", null, null) }],
        };
        Assert.Null(RecordWrites.CheckRequired(withRollup, null, new Dictionary<string, object?> { ["subject"] = "Printer", ["priority"] = 2 }, onlyMapped: false));
        // no map (a flow effect): the refusal names the field for the form
        var missing = RecordWrites.CheckRequired(withRollup, null, new Dictionary<string, object?> { ["subject"] = "Printer" }, onlyMapped: false);
        Assert.Equal("'priority' is required.", missing!.FormError!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void A_status_move_recomputes_and_refreshes_rollups_but_checks_no_save_rule()
    {
        Assert.Equal(["compute", "rollups"], RecordWrites.AfterStatusMoveSteps(Type()));
        Assert.DoesNotContain("rules", RecordWrites.AfterStatusMoveSteps(Type()));
    }
}
