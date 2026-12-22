using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1284 (E1-A6 part a of SCRUM-1250): a text field of a model may be numbered (<c>numbering</c>, the record engine's <see cref="RecordNumbering"/> pattern); the engine fills it inside the
/// insert as it does for a record type, and the derived form shows it read-only and not required. Synthetic data only.
/// </summary>
public sealed class ModelNumberingTests
{
    private const string Request = """
        { "titleField": "request-no",
          "fields": [
            { "slug": "request-no", "type": "text", "maxLength": 30, "required": true, "numbering": "TXR-{jyyyy}-{seq:4}", "title": { "fa": "شماره درخواست", "en": "Request no." } },
            { "slug": "subject", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "موضوع", "en": "Subject" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_text_field_of_a_model_may_be_numbered()
    {
        Assert.Empty(Check(Request));
        var type = ModelRecords.Parse("desk", "request", Request);
        Assert.Equal("TXR-{jyyyy}-{seq:4}", type.Field("request-no")!.Numbering);
        Assert.Null(type.Field("subject")!.Numbering);
    }

    private const string Counted = """
        { "fields": [
            { "slug": "line-count", "type": "number", "numbering": "LC-{seq:3}", "title": { "fa": "تعداد", "en": "Lines" },
              "rollup": { "recordType": "desk.request-line", "parent": "request", "measure": "count" } } ] }
        """;

    public static TheoryData<string, string, string> BadNumbering => new()
    {
        { Request.Replace("\"type\": \"text\", \"maxLength\": 30, \"required\": true, \"numbering\"", "\"type\": \"number\", \"required\": true, \"numbering\"", StringComparison.Ordinal), "/fields/0/numbering", "invalid-pattern" },
        { Request.Replace("TXR-{jyyyy}-{seq:4}", "RSK-{yy}", StringComparison.Ordinal), "/fields/0/numbering", "invalid-pattern" },
        { Request.Replace("TXR-{jyyyy}-{seq:4}", "TXR-{jyyyy}", StringComparison.Ordinal), "/fields/0/numbering", "invalid-pattern" },
        { Request.Replace("TXR-{jyyyy}-{seq:4}", "TXR-{jyyyy}-{seq:0}", StringComparison.Ordinal), "/fields/0/numbering", "invalid-pattern" },
        { Request.Replace("\"numbering\": \"TXR-{jyyyy}-{seq:4}\"", "\"numbering\": \"TXR-{jyyyy}-{seq:4}\", \"formula\": \"'x'\"", StringComparison.Ordinal), "/fields/0/numbering", "overlap" },
        // RecordRollups.Validate reports the overlap on the field's rollup (RecordRollups.cs: at += "/rollup")
        { Counted, "/fields/0/rollup", "overlap" },
    };

    [Theory]
    [MemberData(nameof(BadNumbering))]
    public void A_bad_numbering_is_refused(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void A_bad_numbering_is_not_read_by_the_engine()
    {
        var type = ModelRecords.Parse("desk", "request", Request.Replace("TXR-{jyyyy}-{seq:4}", "TXR-{jyyyy}", StringComparison.Ordinal));
        Assert.Null(type.Field("request-no")!.Numbering);   // a draft that does not validate never makes the insert work out a prefix it cannot
    }

    private const string PerDocument = """
        { "fields": [
            { "slug": "document", "type": "lookup", "target": "desk.document", "title": { "fa": "مدرک", "en": "Document" } },
            { "slug": "comment-no", "type": "text", "maxLength": 30, "numbering": "C-{seq:3}", "numberingScope": ["document"], "title": { "fa": "شماره", "en": "No" } } ] }
        """;

    [Fact]
    public void SCRUM_1250_numberingScope_counts_the_sequence_per_value_of_the_scope_fields()
    {
        Assert.Empty(Check(PerDocument));
        var type = ModelRecords.Parse("desk", "comment", PerDocument);
        var field = type.Field("comment-no")!;
        Assert.Equal(["document"], field.NumberingScope);

        var parameters = new List<object?> { "user", "C-" };
        var where = RecordNumbering.ScopeWhere(type, field, new Dictionary<string, object?> { ["document"] = 7 }, parameters);
        Assert.Equal(" AND " + RecordSql.Column(type, "document") + " = @p2", where);
        Assert.Equal([ "user", "C-", 7 ], parameters);
        var sql = RecordNumbering.NextSql(type, field, "@p1", 2, where);
        Assert.Contains("AND LEN(" + RecordSql.Column(type, "comment-no") + ") > 2 AND " + RecordSql.Column(type, "document") + " = @p2", sql, StringComparison.Ordinal);

        // a record without a value counts among the rows without one; a field without a scope adds nothing and the statement is the table-wide one
        Assert.EndsWith("IS NULL", RecordNumbering.ScopeWhere(type, field, new Dictionary<string, object?>(), new List<object?>()), StringComparison.Ordinal);
        Assert.Equal("", RecordNumbering.ScopeWhere(ModelRecords.Parse("desk", "request", Request), ModelRecords.Parse("desk", "request", Request).Field("request-no")!, new Dictionary<string, object?>(), new List<object?>()));
    }

    public static TheoryData<string, string> BadScope => new()
    {
        { PerDocument.Replace("\"numberingScope\": [\"document\"]", "\"numberingScope\": [\"nothing\"]", StringComparison.Ordinal), "unknown-field" },
        { PerDocument.Replace("\"numberingScope\": [\"document\"]", "\"numberingScope\": [\"comment-no\"]", StringComparison.Ordinal), "unknown-field" },
        { PerDocument.Replace("\"numberingScope\": [\"document\"]", "\"numberingScope\": []", StringComparison.Ordinal), "wrong-type" },
        { PerDocument.Replace("\"numbering\": \"C-{seq:3}\", ", "", StringComparison.Ordinal), "wrong-type" },
    };

    [Theory]
    [MemberData(nameof(BadScope))]
    public void SCRUM_1250_a_bad_numberingScope_is_refused_and_never_read(string payload, string code)
    {
        Assert.Contains(Check(payload), e => e.Pointer == "/fields/1/numberingScope" && e.Code == code);
        if (code == "wrong-type") Assert.Null(ModelRecords.Parse("desk", "comment", payload).Field("comment-no")!.NumberingScope);
    }

    [Fact]
    public void The_prefix_follows_the_jalali_year()
    {
        Assert.Equal("TXR-1405-", RecordNumbering.Prefix("TXR-{jyyyy}-{seq:4}", new DateTime(2026, 12, 11)));
        Assert.Equal(4, RecordNumbering.Width("TXR-{jyyyy}-{seq:4}"));
    }

    [Fact]
    public void The_derived_create_form_shows_a_numbered_field_read_only_and_not_required()
    {
        var info = ModelInfo.From(new PublishedDefinition("model", "desk.request", "core", 1, Request, "h1", """{ "fa": "درخواست", "en": "Request" }"""))!;
        var fields = ModelDefaults.Form(info)["fields"]!.AsArray().Select(f => f!.AsObject()).ToDictionary(f => (string)f["name"]!);
        var number = fields["request-no"];
        Assert.True((bool?)number["readOnly"]);
        Assert.Null(number["required"]);
        Assert.Equal("Given on save", (string?)number["helpText"]!["en"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)number["helpText"]!["fa"]));
        Assert.Null(number["readOnlyWhen"]);
        Assert.True((bool?)fields["subject"]["required"]);   // the other fields as before
        Assert.Null(fields["subject"]["readOnly"]);
        // the save keeps the field, so a number a form posts is kept (a read-only field keeps the stored value on edit, FormEngine.Validate)
        Assert.True(ModelDefaults.Saved(info.Field("request-no")!));
    }

    [Fact]
    public void A_numbered_field_keeps_its_own_help()
    {
        var payload = Request.Replace("\"numbering\": \"TXR-{jyyyy}-{seq:4}\"", "\"numbering\": \"TXR-{jyyyy}-{seq:4}\", \"help\": { \"fa\": \"شماره را سامانه می‌دهد.\", \"en\": \"The system gives the number.\" }", StringComparison.Ordinal);
        Assert.Empty(Check(payload));
        var info = ModelInfo.From(new PublishedDefinition("model", "desk.request", "core", 1, payload, "h2", """{ "fa": "درخواست", "en": "Request" }"""))!;
        Assert.Equal("The system gives the number.", (string?)ModelDefaults.FormField(info.Field("request-no")!)!["helpText"]!["en"]);
    }

    [Fact]
    public void A_record_type_keeps_its_numbering()
    {
        const string risk = """
            { "fields": [ { "name": "code", "type": "text", "maxLength": 30, "numbering": "RSK-{jyyyy}-{seq:4}", "required": true, "title": { "fa": "شماره", "en": "Number" } } ] }
            """;
        Assert.Empty(new RecordTypeKind().Validate(risk, new DefinitionLimits()));
        Assert.Equal("RSK-{jyyyy}-{seq:4}", RecordTypeKind.Parse("desk-risk", risk).Field("code")!.Numbering);
        Assert.Contains(new RecordTypeKind().Validate(risk.Replace("RSK-{jyyyy}-{seq:4}", "RSK-{yy}", StringComparison.Ordinal), new DefinitionLimits()), e => e.Pointer == "/fields/0/numbering" && e.Code == "invalid-pattern");
        Assert.Contains(new RecordTypeKind().Validate(risk.Replace("\"required\": true", "\"required\": true, \"compute\": \"'x'\"", StringComparison.Ordinal), new DefinitionLimits()), e => e.Pointer == "/fields/0/numbering" && e.Code == "overlap");
    }
}
