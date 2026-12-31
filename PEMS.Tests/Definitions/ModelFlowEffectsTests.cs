using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B4 of SCRUM-1250): the effects of a model flow write through the record pipeline (RecordWrites): create-record builds its row from the target's defaults, the back link and its
/// <c>values</c> (expressions over record and user), then the create pipeline writes it; set-field goes through the update pipeline; a move asks for the computed fields and the rollups.
/// Pure, synthetic slugs only.
/// </summary>
public sealed class ModelFlowEffectsTests
{
    private const string InstrumentPayload = """
        { "fields": [
            { "slug": "tag", "type": "text", "maxLength": 40, "title": { "fa": "برچسب", "en": "Tag" } },
            { "slug": "next-due", "type": "date", "title": { "fa": "سررسید بعدی", "en": "Next due" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string WorkOrderPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "required": true, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "due-date", "type": "date", "title": { "fa": "سررسید", "en": "Due date" } },
            { "slug": "priority", "type": "text", "maxLength": 20, "default": "normal", "title": { "fa": "اولویت", "en": "Priority" } },
            { "slug": "instrument", "type": "lookup", "target": "lab.instrument", "title": { "fa": "دستگاه", "en": "Instrument" } } ] }
        """;

    private const string Workflow = """
        { "slug": "instrument", "model": "instrument",
          "statuses": [
            { "slug": "in-service", "title": { "en": "In service", "fa": "در خدمت" }, "initial": true },
            { "slug": "calibrating", "title": { "en": "Calibrating", "fa": "در کالیبراسیون" } } ],
          "transitions": [
            { "slug": "calibrate", "title": { "en": "Calibrate", "fa": "کالیبراسیون" }, "from": [ "in-service" ], "to": "calibrating",
              "effects": [ { "kind": "create-record", "model": "work.work-order", "field": "instrument",
                             "values": { "title": "'Calibration ' + record.tag", "due-date": "record['next-due']" } } ] } ] }
        """;

    private static RecordModel Instrument() => ModelRecords.Parse("lab", "instrument", InstrumentPayload);
    private static RecordModel WorkOrder() => ModelRecords.Parse("work", "work-order", WorkOrderPayload);
    private static FlowEffect Effect(string json = Workflow) => ModelFlow.Parse("lab.instrument", json)!.Transitions.Single().Effects.Single();

    [Fact]
    public void values_must_name_fields_of_the_target_and_compile()
    {
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(Workflow)!.AsObject()));
        var targets = new Dictionary<string, RecordModel> { ["work.work-order"] = WorkOrder() };
        Assert.Empty(SlugWorkflowShape.ValuesAgainstTargets(JsonNode.Parse(Workflow)!.AsObject(), targets));

        var unknown = Workflow.Replace("\"due-date\": \"record['next-due']\"", "\"deadline\": \"record['next-due']\"", StringComparison.Ordinal);
        Assert.Equal("/transitions/0/effects/0/values/deadline", Assert.Single(SlugWorkflowShape.ValuesAgainstTargets(JsonNode.Parse(unknown)!.AsObject(), targets)).Pointer);

        var broken = Workflow.Replace("'Calibration ' + record.tag", "'Calibration ' +", StringComparison.Ordinal);
        Assert.Equal("/transitions/0/effects/0/values/title", Assert.Single(SlugWorkflowShape.Validate(JsonNode.Parse(broken)!.AsObject())).Pointer);
        var foreignRoot = Workflow.Replace("record.tag", "settings.tag", StringComparison.Ordinal);
        Assert.Equal("/transitions/0/effects/0/values/title", Assert.Single(SlugWorkflowShape.Validate(JsonNode.Parse(foreignRoot)!.AsObject())).Pointer);
    }

    private static JsonObject WithEffect(string effect) => JsonNode.Parse($$"""{ "transitions": [ { "slug": "calibrate", "effects": [ {{effect}} ] } ] }""")!.AsObject();

    [Theory]   // SCRUM-1266: what the step would refuse when it runs is told before the flow is published
    [InlineData("""{ "kind": "set-field", "field": "tag", "value": "'PT-1'" }""", null)]
    [InlineData("""{ "kind": "set-field", "field": "tag" }""", null)]
    [InlineData("""{ "kind": "set-field", "field": "next-due", "value": "now()" }""", null)]
    [InlineData("""{ "kind": "set-field", "field": "next-due", "value": "posted.due" }""", null)]
    [InlineData("""{ "kind": "set-field", "field": "next-due", "value": "'soon'" }""", "/transitions/0/effects/0/value")]
    [InlineData("""{ "kind": "set-field", "field": "tag", "value": "'a text of more than the forty characters a tag may have'" }""", "/transitions/0/effects/0/value")]
    [InlineData("""{ "kind": "set-field", "field": "stage", "value": "'calibrating'" }""", "/transitions/0/effects/0/field")]
    [InlineData("""{ "kind": "set-field", "field": "colour", "value": "'red'" }""", "/transitions/0/effects/0/field")]
    public void Set_field_writes_a_field_of_the_model_with_a_value_that_fits(string effect, string? pointer)
        => Assert.Equal(pointer, SlugWorkflowShape.SetFieldsAgainstModel(WithEffect(effect), Instrument()).SingleOrDefault()?.Pointer);

    [Theory]   // SCRUM-1266
    [InlineData("""{ "kind": "create-record", "model": "work.work-order", "field": "instrument", "values": { "title": "'Check'" } }""", null)]
    [InlineData("""{ "kind": "create-record", "model": "work.work-order", "field": "instrument" }""", "/transitions/0/effects/0/values")]   // its title is required
    [InlineData("""{ "kind": "create-record", "model": "work.work-order", "values": { "title": "'Check'" } }""", null)]
    [InlineData("""{ "kind": "create-record", "model": "work.work-order", "field": "title" }""", "/transitions/0/effects/0/field")]
    [InlineData("""{ "kind": "create-record", "model": "work.work-order", "field": "asset" }""", "/transitions/0/effects/0/field")]
    [InlineData("""{ "kind": "create-record", "model": "work.job", "field": "instrument" }""", "/transitions/0/effects/0/model")]
    [InlineData("""{ "kind": "create-record", "model": "work.work-order", "each": { "model": "work.job" }, "values": { "title": "'Check'" } }""", "/transitions/0/effects/0/each/model")]
    public void Create_record_names_a_model_and_its_lookup_back_to_this_one(string effect, string? pointer)
    {
        var models = new Dictionary<string, RecordModel> { ["work.work-order"] = WorkOrder() };
        Assert.Equal(pointer, SlugWorkflowShape.CreateRecordsAgainstModels(WithEffect(effect), Instrument(), models).SingleOrDefault()?.Pointer);
    }

    [Fact]
    public void The_new_row_is_built_from_defaults_back_link_and_values()
    {
        var record = new Dictionary<string, object?> { ["id"] = 31, ["tag"] = "PT-104", ["next-due"] = new DateTime(2027, 1, 15), ["stage"] = "calibrating" };
        var (row, problem) = ModelFlows.NewRow(Instrument(), 31, record, WorkOrder(), Effect(), "lab.tech", ["Lab.Technician"]);
        Assert.Null(problem);
        Assert.Equal("Calibration PT-104", row!["title"]);
        Assert.Equal(new DateTime(2027, 1, 15), row["due-date"]);
        Assert.Equal("normal", row["priority"]);   // the target's default
        Assert.Equal(31, row["instrument"]);       // the back link
    }

    [Fact]
    public void A_moment_of_the_record_keeps_its_time_and_a_day_stays_a_day_in_values_and_conditions()
    {
        var type = ModelRecords.Parse("lab", "run", """
            { "fields": [
                { "slug": "begun", "type": "datetime", "title": { "fa": "شروع", "en": "Begun" } },
                { "slug": "due", "type": "date", "title": { "fa": "سررسید", "en": "Due" } },
                { "slug": "note", "type": "text", "maxLength": 80, "title": { "fa": "یادداشت", "en": "Note" } } ] }
            """);
        var (begun, due) = (new DateTime(2027, 1, 15, 9, 30, 0), new DateTime(2027, 1, 20));
        var record = new Dictionary<string, object?> { ["begun"] = begun, ["due"] = due, ["note"] = DBNull.Value };
        var into = new Dictionary<string, object?>();
        Assert.Null(ModelFlows.Worked((JsonObject)JsonNode.Parse("""{ "begun": "coalesce(record.begun, now())", "due": "record.begun", "note": "record.due" }""")!, record, type, into, "lab.tech", []));
        Assert.Equal<(object?, object?, object?)>((begun, begun.Date, "2027-01-20"), (into["begun"], into["due"], into["note"]));

        bool Holds(string when) => ModelFlows.EffectHolds(when, record, new Dictionary<string, object?>(), FlowUser.Of("lab.tech", []), new Dictionary<string, string?>(), due.AddHours(8));
        Assert.True(Holds("record.due == today() and record.begun == '2027-01-15T09:30:00' and record.note == null"));
        var step = ModelFlow.Parse("lab.instrument", Workflow)!.Transitions[0] with { Condition = "record.begun > '2027-01-15T09:00:00' and record.due == '2027-01-20'" };
        Assert.True(ModelInbox.Holds(step, record, FlowUser.Of("lab.tech", [])));
    }

    [Fact]
    public void A_value_that_does_not_fit_its_field_refuses_the_step()
    {
        var long_ = Workflow.Replace("'Calibration ' + record.tag", "record.tag + record.tag + record.tag + record.tag", StringComparison.Ordinal)
            .Replace("\"title\": \"", "\"priority\": \"", StringComparison.Ordinal);
        var record = new Dictionary<string, object?> { ["id"] = 31, ["tag"] = "PT-104-ABCDEF", ["next-due"] = null };
        var (row, problem) = ModelFlows.NewRow(Instrument(), 31, record, WorkOrder(), Effect(long_), "lab.tech", []);
        Assert.Null(row);
        Assert.Equal("The value of 'Priority' does not fit its field.", problem!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public void A_back_link_that_is_no_lookup_is_not_set_up()
    {
        var (row, problem) = ModelFlows.NewRow(Instrument(), 31, new Dictionary<string, object?>(), WorkOrder(),
            Effect(Workflow.Replace("\"field\": \"instrument\"", "\"field\": \"title\"", StringComparison.Ordinal)), "lab.tech", []);
        Assert.Null(row);
        Assert.Null(problem);   // the caller refuses with "The workflow is not set up."
    }

    [Fact]
    public void A_status_move_asks_the_pipeline_to_recompute_and_refresh()
        => Assert.Equal(new[] { RecordWrites.Compute, RecordWrites.Rollups }, RecordWrites.AfterStatusMoveSteps);

    [Fact]
    public void A_create_record_without_values_is_unchanged()
    {
        var root = JsonNode.Parse(Workflow)!.AsObject();
        root["transitions"]![0]!["effects"]![0]!.AsObject().Remove("values");
        var plain = Effect(root.ToJsonString());
        Assert.Null(plain.Values);
        var (row, _) = ModelFlows.NewRow(Instrument(), 31, new Dictionary<string, object?>(), WorkOrder(), plain, "lab.tech", []);
        Assert.Equal(new Dictionary<string, object?> { ["priority"] = "normal", ["instrument"] = 31 }, row);
    }
}
