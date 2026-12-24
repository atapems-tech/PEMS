using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Numbering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1080, SCRUM-1130: the engine inputs the letters and the incoming register needed, on synthetic models: they name no module.</summary>
public sealed class CorrespondenceEnginePartsTests
{
    private const string Title = """ "title": { "fa": "م", "en": "T" } """;

    private static RecordType Model(string fields, string more = "") => ModelRecords.Parse("shop", "order", $$"""{ "fields": [ {{fields}} ]{{more}} }""");

    // ---------------------------------------------------------------- numbering
    private const string Cased = """
        { "slug": "code", "type": "text", "numbering": "{yyyy}-{counter:Order:{yyyy}:5}", "numberingWhen": [ { "when": { "kind": "In", "channel": "*" }, "numbering": "IN-{jyyyy:received}-{counter:Order:IN-{jyyyy:received}:4}" } ], "title": { "fa": "م", "en": "T" } },
        { "slug": "kind", "type": "text", "title": { "fa": "م", "en": "T" } }, { "slug": "channel", "type": "text", "title": { "fa": "م", "en": "T" } }, { "slug": "received", "type": "date", "title": { "fa": "م", "en": "T" } }
        """;

    [Theory]
    [InlineData("In", "Email", true)]
    [InlineData("in", "Hand", true)]   // any case, as the field values are compared elsewhere
    [InlineData("In", null, false)]    // "*" is any value, not an empty one
    [InlineData("In", " ", false)]
    [InlineData("Out", "Email", false)]
    public void The_first_case_that_holds_gives_the_number_pattern(string kind, string? channel, bool cased)
    {
        var pattern = Model(Cased).Field("code")!.NumberingOf(new Dictionary<string, object?> { ["kind"] = kind, ["channel"] = channel });
        Assert.StartsWith(cased ? "IN-" : "{yyyy}", pattern);
    }

    [Fact]
    public void A_number_may_hold_the_Jalali_year_of_a_date_field()
    {
        var parts = NumberTokens.Parse("IN-{jyyyy:received}", out var error);
        Assert.Null(error);
        Assert.Contains("received", NumberTokens.Paths(parts!));
        Assert.NotNull(NumberTokens.Check("IN-{jyyyy:}"));
    }

    [Fact]
    public void A_department_code_may_come_from_a_field_of_the_record()
    {
        Assert.True(NumberTokens.IsUserPath("department.Code@sender-department"));
        Assert.Equal(("Code", "sender-department"), NumberTokens.UserPath("department.Code@sender-department"));
        Assert.Equal(("Code", (string?)null), NumberTokens.UserPath("department.Code"));
        Assert.False(NumberTokens.IsUserPath("department.Code@a@b"));
    }

    // ---------------------------------------------------------------- where
    [Fact]
    public void The_rows_of_an_exists_are_narrowed_with_the_operators_of_a_where()
    {
        Assert.True(RecordWhereGroups.MemberShape(JsonNode.Parse("""{ "ne": "Completed" }""")));
        Assert.True(RecordWhereGroups.MemberShape(JsonNode.Parse("""{ "in": ["a", "b"] }""")));
        Assert.True(RecordWhereGroups.MemberShape(JsonValue.Create("Pending")));
        Assert.False(RecordWhereGroups.MemberShape(JsonNode.Parse("""{ "like": "x" }""")));
        Assert.False(RecordWhereGroups.MemberShape(JsonNode.Parse("{}")));
        var values = new List<object?>();
        string Param(object? v) { values.Add(v); return "@p" + (values.Count - 1); }
        var sql = RecordWhereGroups.MemberCondition("c.[Status]", JsonNode.Parse("""{ "notIn": ["Closed", "Rejected"] }""")!.AsObject(), Param);
        Assert.Equal(["Closed", "Rejected"], values.Select(v => v?.ToString()));
        Assert.Contains("NOT IN (@p0, @p1)", sql);
        Assert.DoesNotContain("Closed", sql);   // a value is always a parameter
    }

    // ---------------------------------------------------------------- flow timers by age
    private static string Flow(string timer) => $$"""
        { "slug": "order", "model": "order",
          "statuses": [ { "slug": "open", {{Title}}, "initial": true }, { "slug": "archived", {{Title}}, "final": true } ],
          "transitions": [ { "slug": "archive", {{Title}}, "from": [ "open" ], "to": "archived", "roles": [ "R" ] } ],
          "timers": [ {{timer}} ] }
        """;

    private const string ByAge = """{ "where": { "placed": { "lt": "param:cutoff" } }, "age": { "setting": "Shop:ArchiveAfterYears", "unit": "years" }, "transition": "archive" }""";

    [Fact]
    public void A_timer_by_age_works_out_its_day_from_a_setting_and_is_off_without_one()
    {
        Assert.Empty(SlugWorkflowShape.Validate(JsonNode.Parse(Flow(ByAge))!.AsObject()));
        var timer = ModelFlow.Parse("shop.order", Flow(ByAge))!.Timers.Single();
        var now = new DateTime(2026, 12, 24, 5, 0, 0);
        Assert.Equal(now.AddYears(-3), ModelFlowTimers.Cutoff(timer, "3", now));
        foreach (var off in new[] { null, "", "0", "-1", "x" }) Assert.Null(ModelFlowTimers.Cutoff(timer, off, now));
    }

    [Fact]
    public void A_timer_by_age_needs_a_where_and_a_move()
    {
        Assert.NotEmpty(SlugWorkflowShape.Validate(JsonNode.Parse(Flow(ByAge.Replace(", \"transition\": \"archive\"", "", StringComparison.Ordinal)))!.AsObject()));
        Assert.NotEmpty(SlugWorkflowShape.Validate(JsonNode.Parse(Flow("""{ "age": { "setting": "S", "unit": "years" }, "transition": "archive" }"""))!.AsObject()));
    }

    // ---------------------------------------------------------------- a row for every row of a platform table
    private const string Party = """ { "slug": "name", "type": "text", "title": { "fa": "م", "en": "T" } }, { "slug": "code", "type": "text", "title": { "fa": "م", "en": "T" } }, { "slug": "kind", "type": "text", "title": { "fa": "م", "en": "T" } }, { "slug": "vendor", "type": "lookup", "target": "entity:Vendor", "title": { "fa": "م", "en": "T" } } """;

    private static List<DefinitionFieldError> Follow(string follows)
    {
        var errors = new List<DefinitionFieldError>();
        RecordFollows.Validate(JsonNode.Parse(follows), Model(Party), EntityCatalog.Default(), errors);
        return errors;
    }

    [Fact]
    public void A_model_that_follows_a_table_makes_its_rows_from_the_named_properties()
    {
        const string follows = """{ "entity": "Vendor", "field": "vendor", "values": { "name": "{Name}", "code": "{VendorCode}", "kind": "Vendor" } }""";
        Assert.Empty(Follow(follows));
        var row = RecordFollows.RowOf(RecordFollows.Parse(JsonNode.Parse(follows))!, new Dictionary<string, object?> { ["id"] = 7, ["Name"] = " Acme ", ["VendorCode"] = null });
        Assert.Equal(7, row["vendor"]);
        Assert.Equal("Acme", row["name"]);
        Assert.Null(row["code"]);
        Assert.Equal("Vendor", row["kind"]);
    }

    [Theory]
    [InlineData("""{ "entity": "Nothing", "field": "vendor", "values": { "name": "{Name}" } }""", "/follows/entity")]
    [InlineData("""{ "entity": "Vendor", "field": "name", "values": { "name": "{Name}" } }""", "/follows/field")]
    [InlineData("""{ "entity": "Vendor", "field": "vendor", "values": { "other": "x" } }""", "/follows/values/other")]
    [InlineData("""{ "entity": "Vendor", "field": "vendor", "values": { "name": "{Secret}" } }""", "/follows/values/name")]
    [InlineData("""{ "entity": "Vendor", "field": "vendor" }""", "/follows/values")]
    public void A_wrong_follows_is_named(string follows, string pointer) => Assert.Contains(Follow(follows), e => e.Pointer == pointer);

    // ---------------------------------------------------------------- a picture inside a text
    [Theory]
    [InlineData(""", "inline": true""", null)]
    [InlineData("", "/row")]                                   // without inline a row is asked, whatever the folder is
    [InlineData(""", "inline": false""", "/inline")]
    [InlineData(""", "inline": true, "row": { "entity": "Employee" }""", "/inline")]
    public void A_picture_inside_a_text_is_stored_without_a_row_only_when_the_definition_says_so(string more, string? pointer)
    {
        var errors = new ImageSaveAction(null!, null!, EntityCatalog.Default()).ValidateParameters(JsonNode.Parse("""{ "field": "file", "folder": "letter-images" """ + more + " }")!.AsObject());
        if (pointer is null) Assert.Empty(errors); else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    // ---------------------------------------------------------------- values worked out for a text
    [Fact]
    public void A_refusal_names_what_the_rule_found()
    {
        const string rules = """[ { "when": "!isEmpty(except(tokens(values.name), ['Date']))", "show": { "found": "except(tokens(values.name), ['Date'])" }, "message": { "fa": "ناشناخته: {found}", "en": "Unknown: {found}" } } ]""";
        var errors = new List<DefinitionFieldError>();
        RecordRules.Validate(JsonNode.Parse(rules), Model(Party), errors);
        Assert.Empty(errors);
        var none = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>();
        var settings = new Dictionary<string, IReadOnlyDictionary<string, object?>>();
        var broken = RecordRules.Broken(RecordRules.Parse(JsonNode.Parse(rules))!, new Dictionary<string, object?> { ["name"] = "{{Bogus}} {{Date}} {{Other}}" }, settings, none, DateTime.Now);
        Assert.Equal("Unknown: Bogus, Other", RecordRules.MessageOf(broken!).Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.Null(RecordRules.Broken(RecordRules.Parse(JsonNode.Parse(rules))!, new Dictionary<string, object?> { ["name"] = "{{Date}}" }, settings, none, DateTime.Now));
        MessageValues.Validate(JsonNode.Parse("""{ "Bad-Name": "1", "ok": "nothing(" }"""), "/x", RecordRules.Roots, errors);
        Assert.Equal(["/x/show/Bad-Name", "/x/show/ok"], errors.Select(e => e.Pointer));
    }

    // ---------------------------------------------------------------- user choices
    [Fact]
    public void Choices_by_relation_show_managers_then_peers_then_the_people_below()
    {
        var relations = new PEMS.Application.Organization.OrgRelations([1], [new(4, "Bo", null, 1)], [3]);
        Assert.Equal([0, 1, 2, 3, 3], new int?[] { 1, 3, 4, 9, null }.Select(e => UserOptionsProvider.RelationRank(relations, e)));
    }

    [Fact]
    public void A_gate_belongs_to_a_source_of_one_row()
    {
        static IEnumerable<string> Check(string where) => new RecordGridProvider(null!).ValidateParameters(JsonNode.Parse($$"""{ "recordType": "shop.order", "fields": ["name"], "gate": "edit", "where": {{where}} }""")!.AsObject()).Select(e => e.Pointer);
        Assert.DoesNotContain("/gate", Check("""{ "id": "param:id" }"""));
        Assert.Contains("/gate", Check("""{ "name": "x" }"""));
    }

    // ---------------------------------------------------------------- the daily run
    [Theory]
    [InlineData("07:30", 7, 30)]
    [InlineData(" 23:59 ", 23, 59)]
    [InlineData("00:00", 0, 0)]
    [InlineData("25:00", 7, 30)]
    [InlineData("7:30pm", 7, 30)]
    [InlineData("", 7, 30)]
    [InlineData(null, 7, 30)]
    public void The_time_of_a_daily_run_falls_back_to_the_default(string? text, int h, int m) => Assert.Equal(new TimeSpan(h, m, 0), ReminderSchedule.ParseTime(text));

    [Fact]
    public void The_next_run_is_today_when_the_time_is_ahead_and_else_tomorrow()
    {
        var t = new TimeSpan(7, 30, 0);
        Assert.Equal(new DateTime(2026, 3, 10, 7, 30, 0), ReminderSchedule.NextRun(new DateTime(2026, 3, 10, 6, 0, 0), t));
        Assert.Equal(new DateTime(2026, 3, 11, 7, 30, 0), ReminderSchedule.NextRun(new DateTime(2026, 3, 10, 7, 30, 0), t));
        Assert.Equal(new DateTime(2026, 4, 1, 7, 30, 0), ReminderSchedule.NextRun(new DateTime(2026, 3, 31, 12, 0, 0), t));
    }
}
