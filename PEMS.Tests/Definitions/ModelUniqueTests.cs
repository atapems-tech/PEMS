using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1284 (E1-A1 of SCRUM-1250): a model field may be <c>unique</c> and a model may declare <c>unique</c> rules over several fields, read by the record engine's unique check
/// (<c>RecordWriteAction.CheckUniqueAsync</c>) as a record type's are. The definition check is the record type's. Synthetic data only.
/// </summary>
public sealed class ModelUniqueTests
{
    private const string Ticket = """
        { "titleField": "code",
          "fields": [
            { "slug": "category", "type": "lookup", "target": "desk.category", "required": true, "title": { "fa": "دسته", "en": "Category" } },
            { "slug": "code", "type": "text", "maxLength": 30, "required": true, "unique": true, "title": { "fa": "کد", "en": "Code" } },
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ],
          "unique": [ { "fields": [ "category", "name" ], "ignoreEmpty": true,
                        "message": { "fa": "این نام در این دسته هست.", "en": "This name already exists in this category." } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static RecordType Parse(string payload) => ModelRecords.Parse("desk", "ticket", payload);

    private static IReadOnlyList<string?> Names(JsonNode? node) => (node as JsonArray ?? []).Select(n => (string?)n).ToList();

    private static string WithRules(string rules)
        => Ticket[..Ticket.IndexOf("\"unique\": [ {", StringComparison.Ordinal)] + "\"unique\": " + rules + " }";

    [Fact]
    public void A_model_field_may_be_unique()
    {
        Assert.Empty(Check(Ticket));
        var type = Parse(Ticket);
        Assert.True(type.Field("code")!.Unique);
        Assert.False(type.Field("name")!.Unique);
    }

    [Fact]
    public void A_model_declares_unique_rules_over_several_fields()
    {
        var rule = Assert.Single(Parse(Ticket).UniqueRules!);
        Assert.Equal(new[] { "category", "name" }, Names(rule["fields"]));
        Assert.True((bool?)rule["ignoreEmpty"]);
        Assert.Equal("This name already exists in this category.", (string?)rule["message"]!["en"]);
    }

    public static TheoryData<string, string, string> BadRules => new()
    {
        { WithRules("{}"), "/unique", "wrong-type" },
        { WithRules("""[ { "fields": [] } ]"""), "/unique/0", "wrong-type" },
        { WithRules("""[ { "fields": ["nope"] } ]"""), "/unique/0/fields", "unknown-field" },
        { WithRules("""[ { "fields": ["code"], "where": 1 } ]"""), "/unique/0/where", "wrong-type" },
        { WithRules("""[ { "fields": ["code"], "message": { "en": "Taken." } } ]"""), "/unique/0/message", "missing-translation" },
        { WithRules("""[ { "fields": ["code"], "ignoreEmpty": "yes" } ]"""), "/unique/0/ignoreEmpty", "wrong-type" },
        { Ticket.Replace("\"unique\": true", "\"unique\": \"yes\"", StringComparison.Ordinal), "/fields/1/unique", "wrong-type" },
    };

    [Theory]
    [MemberData(nameof(BadRules))]
    public void A_bad_unique_rule_is_refused_at_its_pointer(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void A_model_names_the_model_in_its_unique_messages_in_fa_and_en()
    {
        var error = Assert.Single(Check(WithRules("""[ { "fields": ["nope"] } ]""")), e => e.Pointer == "/unique/0/fields");
        Assert.Contains("of the model", error.Message, StringComparison.Ordinal);
        Assert.Contains("مدل", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("record type", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rollup_field_cannot_be_unique()
    {
        var payload = """
            { "fields": [
                { "slug": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } },
                { "slug": "line-count", "type": "number", "unique": true, "title": { "fa": "تعداد ردیف‌ها", "en": "Lines" },
                  "rollup": { "recordType": "desk.ticket-line", "parent": "ticket", "measure": "count" } } ] }
            """;
        var errors = Check(payload);
        // RecordRollups.Validate reports the overlap on the field's rollup (RecordRollups.cs: at += "/rollup"), and unique is no longer an unknown property of a model field
        Assert.Contains(errors, e => e.Pointer == "/fields/1/rollup" && e.Code == "overlap");
        Assert.DoesNotContain(errors, e => e.Pointer == "/fields/1/unique");
    }

    [Fact]
    public void A_unique_rule_may_name_a_system_column()
    {
        Assert.Empty(Check(WithRules("""[ { "fields": ["created-by", "code"] } ]""")));
        Assert.Equal(new[] { "created-by", "code" }, Names(Assert.Single(Parse(WithRules("""[ { "fields": ["created-by", "code"] } ]""")).UniqueRules!)["fields"]));
    }

    [Fact]
    public void A_record_type_reads_unique_as_before()
    {
        const string loan = """
            { "fields": [
                { "name": "code", "type": "text", "maxLength": 30, "unique": true, "title": { "fa": "کد", "en": "Code" } },
                { "name": "toolName", "type": "text", "maxLength": 100, "title": { "fa": "ابزار", "en": "Tool" } } ],
              "unique": [ { "fields": ["toolName", "createdBy"], "ignoreEmpty": false, "message": { "fa": "تکراری", "en": "Exists" } } ] }
            """;
        Assert.Empty(new RecordTypeKind().Validate(loan, new DefinitionLimits()));
        var type = RecordTypeKind.Parse("desk-loan", loan);
        Assert.True(type.Field("code")!.Unique);
        var rule = Assert.Single(type.UniqueRules!);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{ "fields": ["toolName", "createdBy"], "ignoreEmpty": false, "message": { "fa": "تکراری", "en": "Exists" } }"""), rule));
        var bad = new RecordTypeKind().Validate(loan.Replace("\"createdBy\"", "\"nope\"", StringComparison.Ordinal), new DefinitionLimits());
        var error = Assert.Single(bad, e => e.Pointer == "/unique/0/fields");
        Assert.Equal("unknown-field", error.Code);
        Assert.Contains("of the record type", error.Message, StringComparison.Ordinal);
        Assert.Contains(new RecordTypeKind().Validate(loan.Replace("\"unique\": true", "\"unique\": \"yes\"", StringComparison.Ordinal), new DefinitionLimits()), e => e.Pointer == "/fields/0/unique" && e.Code == "wrong-type");
    }
}
