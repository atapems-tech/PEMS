using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1350: a rule set of a model that only the writes that name it ask, the text of the changed fields of a write, the row cap of record.update-where, and a values.compute that only refuses.</summary>
public sealed class RuleSetAndChangesTests
{
    private const string Payload = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "due", "type": "date", "title": { "fa": "سررسید", "en": "Due" } },
            { "slug": "hours", "type": "decimal", "title": { "fa": "ساعت", "en": "Hours" } } ],
          "rules": [
            { "set": "content", "when": "isEmpty(values.title)", "message": { "fa": "عنوان لازم است.", "en": "A title is needed." } },
            { "when": "values.hours < 0", "message": { "fa": "منفی", "en": "Negative." } },
            { "on": "delete", "when": "values.hours > 0", "message": { "fa": "ساعت دارد", "en": "Has hours." } } ] }
        """;

    private static readonly RecordType Type = ModelRecords.Parse("shop", "order", Payload);

    [Fact]
    public void A_write_asks_the_rules_without_a_set_first_and_a_set_only_when_it_names_it()
    {
        Assert.Empty(new ModelDefinitionKind().Validate(Payload, new DefinitionLimits()));
        Assert.Equal(new string?[] { null }, RecordRules.Asked(Type, null, deleting: false)!.Select(r => r.Set));
        Assert.Equal(new[] { null, "content" }, RecordRules.Asked(Type, "content", deleting: false)!.Select(r => r.Set));
        Assert.Equal("values.hours > 0", Assert.Single(RecordRules.Asked(Type, null, deleting: true)!).When);
    }

    [Fact]
    public void A_set_no_rule_has_is_never_a_write_without_its_checks()
        => Assert.Null(RecordRules.Asked(Type, "contents", deleting: false));

    [Fact]
    public void A_unique_rule_of_a_set_is_asked_only_by_a_write_that_names_it()
    {
        var json = Payload.Insert(Payload.LastIndexOf('}'), """, "unique": [ { "fields": ["title"] }, { "fields": ["due"], "set": "form" } ]""");
        Assert.Empty(new ModelDefinitionKind().Validate(json, new DefinitionLimits()));
        var type = ModelRecords.Parse("shop", "order", json);
        Assert.Equal(new string?[] { null }, RecordRules.Asked(type, "form", deleting: false)!.Select(r => r.Set));   // a set of unique rules alone is a set
        Assert.Equal("title", (string?)Assert.Single(type.AlwaysUnique)["fields"]![0]);
        Assert.Contains(new ModelDefinitionKind().Validate(json.Replace("\"form\"", "\"The form\""), new DefinitionLimits()), e => e.Pointer == "/unique/1/set");
    }

    [Theory]
    [InlineData("\"set\": \"Content rules\"")]
    [InlineData("\"set\": \"content\", \"on\": \"delete\"")]
    public void A_set_name_is_a_slug_and_a_delete_rule_has_none(string set)
        => Assert.Contains(new ModelDefinitionKind().Validate(Payload.Replace("\"set\": \"content\"", set), new DefinitionLimits()), e => e.Pointer.EndsWith("/set", StringComparison.Ordinal));

    private static readonly JsonObject Changes = (JsonObject)JsonNode.Parse("""{ "changes": { "empty": "null", "fields": { "title": "Title", "due": "DueDate", "hours": "Hours" } } }""")!;

    private static Dictionary<string, object?> Row(string? title, DateTime? due, decimal? hours) => new() { ["title"] = title, ["due"] = due, ["hours"] = hours };

    [Fact]
    public void The_changes_are_one_line_for_each_named_field_that_differs()
    {
        var before = Row("A", null, 2.50m);
        Assert.Equal("Title: A -> B\nDueDate: null -> 2026-12-24", RecordChanges.Text(Changes, before, Row("B", new DateTime(2026, 12, 24), 2.5m)));
        Assert.Equal("", RecordChanges.Text(Changes, before, before));
        Assert.Equal("Hours: 2.5 -> null", RecordChanges.Text(Changes, before, Row("B", null, null), new HashSet<string> { "title" }));   // a field the user may not read tells nothing
        Assert.Equal("", RecordChanges.Text([], before, Row("B", null, null)));
    }

    [Fact]
    public void Changes_names_at_least_one_field_and_knows_its_properties()
    {
        static List<DefinitionFieldError> Check(string json) { var errors = new List<DefinitionFieldError>(); RecordChanges.Check((JsonObject)JsonNode.Parse(json)!, errors); return errors; }
        Assert.Empty(Check(Changes.ToJsonString()));
        Assert.Contains(Check("""{ "changes": { } }"""), e => e.Pointer == "/changes/fields");
        Assert.Contains(Check("""{ "changes": { "fields": { "title": "Title" }, "of": "x" } }"""), e => e.Pointer == "/changes/of");
    }

    [Theory]
    [InlineData("2000", true)]
    [InlineData("0", false)]
    [InlineData("5001", false)]
    public void An_update_of_many_rows_may_raise_its_cap_to_five_thousand(string rows, bool valid)
    {
        var parameters = (JsonObject)JsonNode.Parse($$"""{ "recordType": "shop.order", "maxRows": {{rows}}, "where": { "title": "x" }, "set": { "title": "'y'" } }""")!;
        Assert.Equal(valid, new RecordUpdateWhereAction(null!).ValidateParameters(parameters).All(e => e.Pointer != "/maxRows"));
    }

    [Fact]
    public void A_compute_step_may_only_refuse()
    {
        Assert.Empty(new ValuesComputeStep().ValidateParameters((JsonObject)JsonNode.Parse("""{ "refuse": [ { "when": "values.a == 'x'", "message": { "fa": "نه", "en": "No" } } ] }""")!));
        Assert.NotEmpty(new ValuesComputeStep().ValidateParameters([]));
    }
}
