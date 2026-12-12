using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1258 (W2-C of SCRUM-1250, design §3.4d): a model of the redesign is read and written by the record engine through the same code path as a record type: key <c>m.x</c>, table <c>[m].[x]</c>,
/// slug columns and slug system columns, every identifier bracketed. Today's record types of schema <c>mod</c> are unchanged.
/// </summary>
public sealed class ModelRecordsTests
{
    private const string Payload = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "due-date", "type": "date", "title": { "fa": "سررسید", "en": "Due date" } },
            { "slug": "kind", "type": "choice", "title": { "fa": "نوع", "en": "Kind" },
              "choices": [ { "slug": "open", "title": { "fa": "باز", "en": "Open" } }, { "slug": "closed", "title": { "fa": "بسته", "en": "Closed" } } ] },
            { "slug": "project", "type": "lookup", "target": "survey.project", "title": { "fa": "پروژه", "en": "Project" } },
            { "slug": "old-note", "type": "text", "retired": true, "title": { "fa": "یادداشت", "en": "Note" } } ] }
        """;

    private static RecordType Model() => ModelRecords.Parse("survey", "question", Payload);

    [Fact]
    public void A_model_is_read_as_a_record_type_with_its_slugs()
    {
        var t = Model();
        Assert.True(t.IsModel);
        Assert.Equal("survey", t.Module);
        Assert.Equal("survey.question", t.Key);
        Assert.Equal(new[] { "title", "due-date", "kind", "project" }, t.Fields.Select(f => f.Name));   // a retired field is hidden, its column stays
        Assert.Equal("title", t.TitleField);
        Assert.Equal("survey.project", t.Field("project")!.Target);
        Assert.Equal(new[] { "open", "closed" }, t.Field("kind")!.Choices!.Select(c => c.Slug));
        Assert.Equal("باز", t.Field("kind")!.Choices![0].Title("fa"));
        Assert.Equal("survey.question.read", t.ReadPermission);
        Assert.Equal("survey.question.write", t.CreatePermission);
        Assert.Equal("survey.question.write", t.EditPermission);
        Assert.Equal("survey.question.delete", t.DeletePermission);   // SCRUM-1270
    }

    [Fact]
    public void The_table_and_columns_of_a_model_are_bracketed_slugs()
    {
        var t = Model();
        Assert.Equal("[survey].[question]", RecordSql.Quoted(t.Key));
        Assert.Equal("[due-date]", RecordSql.Column(t, "due-date"));
        Assert.Equal("[is-active]", RecordSql.Column(t, "is-active"));
        Assert.Equal("[is-active]", RecordSql.Sys(t, "isActive"));
        Assert.Equal("[updated-by]", RecordSql.Sys(t, "updatedBy"));
        Assert.Equal("[id]", RecordSql.Sys(t, "id"));
        Assert.Equal("is-active", RecordSql.SystemName(t, "isActive"));
        Assert.Throws<ArgumentException>(() => RecordSql.Column(t, "isActive"));      // a model speaks slugs only
        Assert.Throws<ArgumentException>(() => RecordSql.Column(t, "old-note"));      // retired
        Assert.Equal("record-key", RecordSql.SystemName(t, "recordKey"));             // SCRUM-1303 G-RD: a model's system row key
        Assert.True(t.Readable("created-at"));
        Assert.False(t.Readable("createdAtUtc"));
    }

    [Fact]
    public void A_record_type_of_schema_mod_is_unchanged()
    {
        var t = RecordTypeKind.Parse("km-category", """{ "fields": [ { "name": "code", "type": "text" } ] }""");
        Assert.False(t.IsModel);
        Assert.Equal("[mod].[km_category]", RecordSql.Quoted(t.Key));
        Assert.Equal("[IsActive]", RecordSql.Sys(t, "isActive"));
        Assert.Equal("[Id]", RecordSql.Sys(t, "id"));
        Assert.Equal("isActive", RecordSql.SystemName(t, "isActive"));
        Assert.Equal("[code]", RecordSql.Column(t, "code"));
    }

    [Theory]
    [InlineData("survey.question", true)]
    [InlineData("km-category", false)]
    [InlineData("survey.question.board", false)]
    [InlineData("Survey.Question", false)]
    [InlineData("survey..question", false)]
    public void A_model_key_is_two_slugs(string key, bool model)
    {
        Assert.Equal(model, RecordSql.IsModelKey(key, out _, out _));
        Assert.True(RecordSql.IsTypeKey("km-category"));
        Assert.Equal(model, RecordSql.IsTypeKey(key) && key.Contains('.'));
    }

    [Fact]
    public void A_data_source_and_an_action_may_name_a_model_and_its_slugs()
    {
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(JsonNode.Parse("""{ "recordType": "survey.question", "fields": ["title", "due-date", "is-active"], "search": ["title"], "sort": ["-due-date"] }""")!.AsObject()));
        Assert.Empty(new RecordSaveAction(null!).ValidateParameters(JsonNode.Parse("""{ "recordType": "survey.question", "map": { "title": "title", "due-date": "due-date" } }""")!.AsObject()));
        Assert.Equal("record.save", new RecordSaveAction(null!).Key);
    }

    [Fact]
    public void The_statuses_of_a_model_workflow_label_its_status_field()
    {
        var labels = RecordLookups.StatusLabels("""{ "statuses": [ { "slug": "draft", "title": { "fa": "پیش‌نویس", "en": "Draft" } } ] }""", "fa");
        Assert.Equal("پیش‌نویس", labels["draft"]);
        Assert.Empty(RecordLookups.StatusLabels(null, "en"));
        Assert.Empty(RecordLookups.StatusLabels("not json", "en"));
    }
}
