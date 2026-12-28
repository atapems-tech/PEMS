using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>What the record engine makes of a model: the names in its SQL, the value rules, and the parameter checks of the record providers and handlers.</summary>
public sealed class RecordEngineTests
{
    private const string Sample = """
        { "titleField": "tool-name",
          "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "required": true, "unique": true, "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "tool-name", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "ابزار", "en": "Tool" } },
            { "slug": "category", "type": "lookup", "target": "tool-loans.tool-category", "title": { "fa": "گروه", "en": "Category" } },
            { "slug": "borrower", "type": "user", "required": true, "default": "$user", "title": { "fa": "امانت‌گیرنده", "en": "Borrower" } },
            { "slug": "due-date", "type": "date", "title": { "fa": "سررسید", "en": "Due back" } },
            { "slug": "quantity", "type": "number", "default": 1, "min": 1, "max": 99, "title": { "fa": "تعداد", "en": "Quantity" } },
            { "slug": "cost", "type": "decimal", "precision": 12, "scale": 2, "title": { "fa": "هزینه", "en": "Cost" } },
            { "slug": "returned", "type": "bool", "title": { "fa": "بازگشته", "en": "Returned" } },
            { "slug": "receipt", "type": "file", "title": { "fa": "رسید", "en": "Receipt" } },
            { "slug": "kind", "type": "choice", "list": "tool-loans-kind", "title": { "fa": "نوع", "en": "Kind" } },
            { "slug": "status", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void The_sample_is_valid_and_parses()
    {
        Assert.Empty(Check(Sample));
        var type = ModelRecords.Parse("tool-loans", "loan", Sample);
        Assert.Equal(11, type.Fields.Count);
        Assert.Equal("tool-name", type.TitleField);
        Assert.True(type.Readable("is-active"));
        Assert.False(type.Readable("row-version"));
    }

    [Fact]
    public void Identifiers_come_only_from_the_record_type()
    {
        var type = ModelRecords.Parse("tool-loans", "loan", Sample);
        Assert.Equal("[code]", RecordSql.Column(type, "code"));
        Assert.Equal("[is-active]", RecordSql.Column(type, "is-active"));
        Assert.Throws<ArgumentException>(() => RecordSql.Column(type, "code]; DROP TABLE x; --"));
        Assert.Throws<ArgumentException>(() => RecordSql.Column(type, "row-version"));
        Assert.Throws<ArgumentException>(() => RecordSql.Quoted("Bad_Key"));
        Assert.Throws<ArgumentException>(() => RecordSql.Quoted("a.b]--"));
    }

    [Theory]
    [InlineData("nvarchar", 60, 0, 0, "nvarchar(30)")]
    [InlineData("nvarchar", -1, 0, 0, "nvarchar(max)")]
    [InlineData("decimal", 9, 12, 2, "decimal(12,2)")]
    [InlineData("int", 4, 10, 0, "int")]
    public void An_existing_column_is_described_in_the_words_of_the_definition(string type, int max, int precision, int scale, string expected)
        => Assert.Equal(expected, RecordSql.Declared(type, max, precision, scale));

    [Fact]
    public void A_search_text_is_a_literal_never_a_wildcard()
        => Assert.Equal("%50\\% off\\_now\\[1]%", RecordSql.Like("50% off_now[1]", true, true));

    [Fact]
    public void Values_fit_the_type_size_and_range_of_their_field()
    {
        var type = ModelRecords.Parse("tool-loans", "loan", Sample);
        object? Fit(string field, string? text, string? user = null) => RecordValues.TryConvert(type.Field(field)!, text, user, out var v) ? v : "NOT-FIT";
        Assert.Equal("ab", Fit("code", " ab "));
        Assert.Equal("NOT-FIT", Fit("code", new string('x', 31)));
        Assert.Equal(3, Fit("quantity", "3"));
        Assert.Equal("NOT-FIT", Fit("quantity", "0"));
        Assert.Equal("NOT-FIT", Fit("quantity", "100"));
        Assert.Equal("NOT-FIT", Fit("quantity", "many"));
        Assert.Equal("demo.user", Fit("borrower", "$user", "demo.user"));
        Assert.Equal("NOT-FIT", Fit("quantity", "$user", "demo.user"));
        Assert.Equal(DateTime.Today, Fit("due-date", "$now"));
        Assert.Equal(true, Fit("returned", "true"));
        Assert.Null(Fit("cost", ""));
    }

    [Fact]
    public void The_record_providers_check_their_parameters()
    {
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "fields": ["code", "category", "is-active"], "search": ["code"], "sort": ["-code"], "where": { "borrower": "$user" }, "lookups": [ { "name": "categoryName", "field": "category", "label": "title" } ] }""")));
        Assert.Contains(new RecordGridProvider(null!).ValidateParameters(Obj("""{ "recordType": "ToolLoans", "fields": ["code"] }""")), e => e.Pointer == "/recordType");
        Assert.Contains(new RecordGridProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "fields": ["code"], "search": ["tool-name"] }""")), e => e.Pointer == "/search");
        Assert.Contains(new RecordGridProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "fields": ["code; drop"] }""")), e => e.Pointer == "/fields");
        Assert.Empty(new RecordOptionsProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.tool-category", "label": "title" }""")));
        Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "groupBy": "status", "measures": [ { "name": "loans", "fn": "count" }, { "name": "items", "fn": "sum", "field": "quantity" } ] }""")));
        Assert.Contains(new RecordAggregateProvider(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "groupBy": "status", "measures": [ { "name": "items", "fn": "sum" } ] }""")), e => e.Pointer == "/measures/0/field");
    }

    [Fact]
    public void The_record_handlers_check_their_parameters()
    {
        Assert.Empty(new RecordCreateAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "map": { "code": "code", "tool-name": "tool-name" }, "defaults": { "borrower": "$user" }, "required": ["code"], "unique": [ { "fields": ["code"], "message": { "fa": "تکراری", "en": "Exists" } } ], "redirect": "/p/tool-loans-detail?id={id}" }""")));
        Assert.Contains(new RecordCreateAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan" }""")), e => e.Pointer == "/map");
        Assert.Contains(new RecordCreateAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "map": { "a": "a" }, "redirect": "https://elsewhere" }""")), e => e.Pointer == "/redirect");
        Assert.Contains(new RecordUpdateAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "map": { "a": "a" }, "unique": [ { "fields": [] } ] }""")), e => e.Pointer == "/unique/0");
        Assert.Empty(new RecordDeleteAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "deactivate": true }""")));
        Assert.Empty(new RecordToggleAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "field": "returned" }""")));
        Assert.Contains(new RecordToggleAction(null!).ValidateParameters(Obj("""{ "recordType": "tool-loans.loan", "field": "Returned!" }""")), e => e.Pointer == "/field");
    }

    [Fact]
    public void A_data_source_or_action_naming_a_missing_field_is_reported_at_start()
    {
        var types = new Dictionary<string, RecordType> { ["tool-loans.loan"] = ModelRecords.Parse("tool-loans", "loan", Sample) };
        Assert.Empty(RecordSchemaApplier.Usage("data-source x", Obj("""{ "recordType": "tool-loans.loan", "fields": ["code", "is-active", "created-by"], "where": { "borrower": "$user" } }"""), types));
        Assert.Contains(RecordSchemaApplier.Usage("action y", Obj("""{ "recordType": "tool-loans.loan", "map": { "name": "toolname" } }"""), types), p => p.Contains("'toolname'", StringComparison.Ordinal));
        Assert.Contains(RecordSchemaApplier.Usage("action z", Obj("""{ "recordType": "tool-loans.missing", "map": { "a": "a" } }"""), types), p => p.Contains("does not exist", StringComparison.Ordinal));
    }

    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;
}
