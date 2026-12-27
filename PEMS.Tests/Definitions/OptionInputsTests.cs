using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch A; P7): the inputs of the option providers: fixed first options, a template label or value, the rows left out because another model has a row for them,
/// distinct options, and the flows a help picture can be drawn from. A source without them reads the options as before.
/// </summary>
public sealed class OptionInputsTests
{
    private const string Sprint = """
        { "fields": [
            { "slug": "name", "type": "text", "title": { "fa": "نام", "en": "Name" } },
            { "slug": "state", "type": "text", "title": { "fa": "وضعیت", "en": "State" } },
            { "slug": "start-date", "type": "date", "title": { "fa": "شروع", "en": "Start" } },
            { "slug": "work-space", "type": "number", "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "secret", "type": "text", "read": ["Boss"], "title": { "fa": "محرمانه", "en": "Secret" } } ] }
        """;

    private static RecordType Type() => ModelRecords.Parse("wq", "sprint", Sprint);

    private static JsonObject Parameters(string more) => JsonNode.Parse($$"""{ "recordType": "wq.sprint" {{more}} }""")!.AsObject();

    private static IReadOnlyList<DefinitionFieldError> Checked(string more) => new RecordOptionsProvider(null!).ValidateParameters(Parameters(more));

    [Fact]
    public void The_record_options_check_takes_the_new_inputs_and_a_source_without_them_is_unchanged()
    {
        Assert.Empty(Checked(""));
        Assert.Empty(Checked(""", "value": "id", "label": "name", "order": "start-date", "activeOnly": false, "where": { "state": "Open" }"""));
        Assert.Empty(Checked("""
            , "value": "id", "label": "{name} ({state})", "order": "start-date",
              "first": [ { "value": "", "label": { "fa": "بک‌لاگ", "en": "Backlog" } } ],
              "where": { "work-space": "param:id", "state": { "notIn": ["Closed"] } }
            """));
        Assert.Empty(Checked(""", "value": "{name}|{state}", "label": "{name} / {state}", "distinct": true"""));
        Assert.Empty(Checked(""", "exclude": { "model": "wq.member", "match": { "sprint": "id" }, "where": { "work-space": "param:id" } }"""));
        Assert.Empty(Checked(""", "exclude": { "entity": "Employee", "match": { "EmployeeId": "work-space" } }"""));
    }

    [Theory]
    [InlineData(""", "label": "{name" """, "/label")]
    [InlineData(""", "label": "{Not A Name}" """, "/label")]
    [InlineData(""", "order": "{name}" """, "/order")]                                                       // the order is one field
    [InlineData(""", "first": [ ] """, "/first")]
    [InlineData(""", "first": [ { "value": "", "label": "Backlog" } ] """, "/first")]                        // a label is fa and en
    [InlineData(""", "first": [ { "value": 0, "label": { "fa": "همه", "en": "All" } } ] """, "/first")]     // a value is a text
    [InlineData(""", "first": [ { "value": "", "label": { "fa": "همه", "en": "All" } }, { "value": "", "label": { "fa": "هیچ", "en": "None" } } ] """, "/first")]
    [InlineData(""", "first": [ { "value": "1", "label": { "fa": "۱", "en": "1" } }, { "value": "2", "label": { "fa": "۲", "en": "2" } }, { "value": "3", "label": { "fa": "۳", "en": "3" } }, { "value": "4", "label": { "fa": "۴", "en": "4" } }, { "value": "5", "label": { "fa": "۵", "en": "5" } }, { "value": "6", "label": { "fa": "۶", "en": "6" } } ] """, "/first")]
    [InlineData(""", "exclude": { "model": "member", "match": { "sprint": "id" } } """, "/exclude")]
    [InlineData(""", "exclude": { "model": "wq.member" } """, "/exclude")]
    [InlineData(""", "exclude": { "model": "wq.member", "match": { "sprint": "id" }, "employee": "employee" } """, "/exclude")]   // an exclude names no user
    [InlineData(""", "exclude": { "model": "wq.member", "match": { "sprint": "id" } }, "where": { "notExists": { "model": "wq.x", "match": { "a": "id" } } } """, "/exclude")]
    [InlineData(""", "distinct": "yes" """, "/distinct")]
    [InlineData(""", "where": { "$or": [ { "state": "a" } ] } """, "/where")]
    public void A_wrong_option_input_is_refused(string more, string pointer) => Assert.Contains(Checked(more), e => e.Pointer == pointer);

    [Fact]
    public void First_options_come_before_the_rows_in_both_languages_and_stand_for_a_row_of_the_same_value()
    {
        const string first = """[ { "value": "", "label": { "fa": "بک‌لاگ", "en": "Backlog" } }, { "value": "7", "label": { "fa": "جاری", "en": "Current" } } ]""";
        var rows = new List<FieldOption> { new() { Value = "3", Label = TranslatableText.Literal("Sprint 3") }, new() { Value = "7", Label = TranslatableText.Literal("Sprint 7") } };
        var options = OptionInputs.WithFirst(first, rows);
        Assert.Equal(new[] { "", "7", "3" }, options.Select(o => o.Value));
        Assert.Equal("بک‌لاگ", options[0].Label.Resolve(CultureInfo.GetCultureInfo("fa")));
        Assert.Equal("Backlog", options[0].Label.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Current", options[1].Label.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Same(rows, OptionInputs.WithFirst(null, rows));       // no input: the same options
        Assert.Same(rows, OptionInputs.WithFirst("not json", rows));
    }

    [Fact]
    public void A_template_label_drops_its_empty_parts_and_a_template_value_keeps_every_part()
    {
        var row = new Dictionary<string, object?> { ["id"] = 4, ["name"] = "Sprint 4", ["state"] = "", ["module"] = "hr", ["category"] = null };
        var option = RecordOptionsProvider.Option("{module}|{category}", "{name} ({state})", row);
        Assert.Equal("hr|", option.Value);                                   // a composite value never loses its separator
        Assert.Equal("Sprint 4", option.Label.Resolve(CultureInfo.InvariantCulture));
        row["state"] = "Open"; row["category"] = "leave";
        option = RecordOptionsProvider.Option("{module}|{category}", "{name} ({state})", row);
        Assert.Equal(("hr|leave", "Sprint 4 (Open)"), (option.Value, option.Label.Resolve(CultureInfo.InvariantCulture)));
        option = RecordOptionsProvider.Option("id", "name", row);
        Assert.Equal(("4", "Sprint 4"), (option.Value, option.Label.Resolve(CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void The_options_read_selects_what_the_templates_read_and_distinct_orders_by_what_it_selects()
    {
        var type = Type();
        Assert.Equal("SELECT TOP (2000) [id], [name], [state] FROM [wq].[sprint] WHERE [state] = @p0 ORDER BY [start-date], [name], [state], [id];",
            RecordOptionsProvider.OptionsSql(type, ["[id]", "[name]", "[state]"], " WHERE [state] = @p0", [("[start-date]", false)], ["[name]", "[state]"], distinct: false));
        Assert.Equal("SELECT DISTINCT TOP (2000) [name], [state] FROM [wq].[sprint] ORDER BY [name], [state];",
            RecordOptionsProvider.OptionsSql(type, ["[name]", "[state]"], "", [("[start-date]", false)], ["[name]", "[state]"], distinct: true));
        Assert.Equal("SELECT DISTINCT TOP (2000) [state], [name] FROM [wq].[sprint] ORDER BY [state], [name];",
            RecordOptionsProvider.OptionsSql(type, ["[state]", "[name]"], "", [("[state]", false)], ["[name]"], distinct: true));
        // a label field hidden from the reader is read empty and is no order
        Assert.Equal("SELECT DISTINCT TOP (2000) [name], NULL FROM [wq].[sprint] ORDER BY [name];",
            RecordOptionsProvider.OptionsSql(type, ["[name]", "NULL"], "", [], [], distinct: true));
        // the value is also the label: the second one gets another name, so the order names one column
        Assert.Equal("SELECT TOP (2000) [name], [name] AS [1] FROM [wq].[sprint] ORDER BY [name], [id];",
            RecordOptionsProvider.OptionsSql(type, ["[name]", "[name]"], "", [], ["[name]"], distinct: false));
        // SCRUM-1385: a list of order fields, the next one deciding between equal values; a column stands once in the order, as the database asks
        Assert.Equal("SELECT TOP (2000) [code], [name] FROM [wq].[sprint] ORDER BY [start-date] DESC, [name], [code], [id];",
            RecordOptionsProvider.OptionsSql(type, ["[code]", "[name]"], "", [("[start-date]", true), ("[name]", false)], ["[code]", "[name]"], distinct: false));
        Assert.Equal(new[] { ("start-date", true), ("name", false) }, OptionInputs.Order("[\"-start-date\",\"name\"]"));
        Assert.Equal(new[] { ("name", false) }, OptionInputs.Order("name"));
        Assert.Empty(OptionInputs.Order((string?)null));
        Assert.Equal(2000, RecordOptionsProvider.MaxOptions);   // the cap is unchanged
        Assert.Equal(new[] { "name", "state" }, RecordOptionsProvider.Reads("{name} ({state})"));
        Assert.Equal(new[] { "id" }, RecordOptionsProvider.Reads("id"));
    }

    [Fact]
    public void An_exclude_is_the_not_exists_of_the_where_also_with_a_request_parameter()
    {
        var parameters = new Dictionary<string, string?>
        {
            ["where"] = """{ "state": "Open" }""",
            ["exclude"] = """{ "model": "wq.member", "match": { "sprint": "id" }, "where": { "work-space": "param:id" } }""",
        };
        var where = RecordOptionsProvider.WhereOf(parameters)!;
        Assert.True(RecordFilter.IsWhere(where));
        var bound = WhereWords.BindParams(where, name => name == "id" ? "7" : null)!;
        var p = new List<object?>();
        var filter = new RecordFilter(Type(), p);
        filter.Fixed(bound, "sara");
        Assert.Equal(" WHERE [state] = @p0 AND NOT EXISTS (SELECT 1 FROM [wq].[member] w_m WHERE w_m.[sprint] = [wq].[sprint].[id] AND w_m.[work-space] = @p1)", filter.Sql);
        Assert.Equal("Open", p[0]);
        Assert.Equal("7", Convert.ToString(p[1], CultureInfo.InvariantCulture));
        Assert.Null(WhereWords.BindParams(where, _ => null));   // a missing required parameter: no option (the provider reads no row)
        // no exclude: the where as it is
        Assert.Equal("""{"state":"Open"}""", RecordOptionsProvider.WhereOf(new Dictionary<string, string?> { ["where"] = """{ "state": "Open" }""" })!.ToJsonString());
        // the start check reads the own field an exclude matches
        var types = new Dictionary<string, RecordType> { ["wq.sprint"] = Type() };
        Assert.Empty(RecordSchemaApplier.Usage("data-source x", Parameters(""", "label": "{name} ({state})", "exclude": { "model": "wq.member", "match": { "sprint": "id" } }"""), types));
        Assert.Contains(RecordSchemaApplier.Usage("data-source x", Parameters(""", "label": "{name} ({nope})" """), types), e => e.Contains("'nope' is not a field", StringComparison.Ordinal));
        Assert.Contains(RecordSchemaApplier.Usage("data-source x", Parameters(""", "exclude": { "model": "wq.member", "match": { "sprint": "gone" } }"""), types), e => e.Contains("'gone' is not a field", StringComparison.Ordinal));
    }

    /// <summary>SCRUM-1398: "{number} - {vendor.name}": a label of the row a lookup points to; the source reads the lookup field, and the row it points to is asked for its label.</summary>
    [Fact]
    public void A_label_reads_a_label_of_the_row_a_lookup_points_to()
    {
        var order = ModelRecords.Parse("wq", "order", """
            { "fields": [ { "slug": "number", "type": "text", "maxLength": 20 }, { "slug": "sprint", "type": "lookup", "target": "wq.sprint" },
                          { "slug": "vendor", "type": "lookup", "target": "wq.vendor", "targetLabel": "name", "labelWith": "model" } ] }
            """);
        var vendor = ModelRecords.Parse("wq", "vendor", """{ "fields": [ { "slug": "name", "type": "text", "maxLength": 20 } ] }""");
        var types = new Dictionary<string, RecordType> { ["wq.order"] = order, ["wq.sprint"] = Type(), ["wq.vendor"] = vendor };
        Assert.All(["number", "{number}", "{number} - {vendor.name}", "{sprint.name}"], label => Assert.True(RecordOptionLabels.IsLabel(label), label));
        Assert.All(["vendor.name", "{}", "{number", "{a.b.c}", ""], label => Assert.False(RecordOptionLabels.IsLabel(label), label));
        Assert.Equal(["number", "vendor"], RecordOptionLabels.Own("{number} - {vendor.name}"));
        Assert.Equal(["is-active", "number", "vendor"], RecordFieldGrants.SourceNames(order, new Dictionary<string, string?> { ["recordType"] = "wq.order", ["label"] = "{number} - {vendor.name}" })!.Order(StringComparer.Ordinal));
        Assert.Empty(RecordOptionLabels.Problems("s", "{number} - {vendor.name} {sprint.name}", order, types));
        Assert.Equal(3, RecordOptionLabels.Problems("s", "{vendor.tax-no} {sprint.nope} {number.name}", order, types).Count());   // a field of the vendor, a field of the sprint, a lookup
    }

    [Fact]
    public void Flow_options_offer_every_flow_by_its_module_and_name()
    {
        var options = FlowOptionsProvider.Options(["moc.change", "tasks.item", "tasks.sprint", "not a model key", "hr.leave"]);
        Assert.Equal(new[] { "hr|leave", "moc|change", "tasks|item", "tasks|sprint" }, options.Select(o => o.Value));
        Assert.Equal(new[] { "hr / leave", "moc / change", "tasks / item", "tasks / sprint" }, options.Select(o => o.Label.Resolve(CultureInfo.InvariantCulture)));
        Assert.Empty(FlowOptionsProvider.Options([]));
        var provider = new FlowOptionsProvider(null!);
        Assert.Equal("flow-options", provider.Key);
        Assert.Empty(provider.ValidateParameters(null));
        Assert.Contains(provider.ValidateParameters(new JsonObject { ["module"] = "hr" }), e => e.Code == "unknown-property");
    }

    [Fact]
    public void A_kept_current_value_is_marked_in_every_language_of_the_suffix()
    {
        var suffix = TranslatableText.Of(("en", "not eligible"), ("fa", "غیرمجاز"));
        var marked = OptionInputs.Marked("Ali Reza", suffix);
        Assert.Equal("Ali Reza (not eligible)", marked.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Ali Reza (غیرمجاز)", marked.Resolve(CultureInfo.GetCultureInfo("fa")));
        Assert.Equal("Ali Reza", OptionInputs.Marked("Ali Reza", TranslatableText.Empty).ToString());
    }
}
