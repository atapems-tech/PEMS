using System.Text.Json.Nodes;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (wave 2, batch A; P9): the audit history of one record as a grid source (<c>record-audit</c>): its parameters, the read and what stands before it.</summary>
public sealed class RecordAuditProviderTests
{
    private const string Article = """
        { "adopt": { "entity": "HelpArticle", "table": { "name": "HelpArticles", "key": "HelpArticleId" }, "columns": { "code": "Code" }, "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": null, "updated-at": null, "updated-by": null } },
          "fields": [ { "slug": "code", "type": "text", "title": { "fa": "کد", "en": "Code" } } ] }
        """;

    private static JsonObject Parameters(string more = "") => JsonNode.Parse($$"""{ "recordType": "help.article" {{more}} }""")!.AsObject();

    [Fact]
    public void The_parameters_are_checked()
    {
        var provider = new RecordAuditProvider(null!);
        Assert.Equal("record-audit", provider.Key);
        Assert.Empty(provider.ValidateParameters(Parameters()));
        Assert.Empty(provider.ValidateParameters(Parameters(""", "also": ["HelpArticleTranslation"], "limit": 100, "roles": ["SystemAdmin", "HelpAuthor"]""")));
        Assert.Contains(provider.ValidateParameters(JsonNode.Parse("{ }")!.AsObject()), e => e.Pointer == "/recordType");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "also": []""")), e => e.Pointer == "/also");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "also": ["Help Article"]""")), e => e.Pointer == "/also");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "also": ["A", "B", "C", "D", "E", "F"]""")), e => e.Pointer == "/also");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "limit": 0""")), e => e.Pointer == "/limit");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "limit": 501""")), e => e.Pointer == "/limit");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "roles": []""")), e => e.Pointer == "/roles");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "roles": "SystemAdmin" """)), e => e.Pointer == "/roles");
    }

    [Fact]
    public void The_history_reads_the_rows_of_the_records_entity_and_the_named_ones_newest_first()
    {
        var adopted = ModelRecords.Parse("help", "article", Article);
        Assert.Equal(new[] { "HelpArticle", "HelpArticleTranslation" }, RecordAuditProvider.Entities(adopted, """["HelpArticleTranslation", "HelpArticle", "not a name"]"""));
        Assert.Equal(new[] { "HelpArticle" }, RecordAuditProvider.Entities(adopted, null));
        // a model with its own table is named by its key in the log
        var own = ModelRecords.Parse("wq", "item", """{ "fields": [ { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } } ] }""");
        Assert.Equal(new[] { "wq.item" }, RecordAuditProvider.Entities(own, "not json"));

        var p = new List<object?>();
        Assert.Equal("SELECT TOP (@p0) [Timestamp], [EntityName], [Action], [ChangedFieldsSummary], [UserName] FROM [dbo].[AuditLogs] WHERE [EntityName] IN (@p1, @p2) AND [EntityKeyValue] = @p3 ORDER BY [Timestamp] DESC, [AuditLogId] DESC;",
            RecordAuditProvider.Sql(["HelpArticle", "HelpArticleTranslation"], 42, 100, p));
        Assert.Equal(new object?[] { 100, "HelpArticle", "HelpArticleTranslation", "42" }, p);   // the key is the text the log keeps

        Assert.Equal(100, RecordAuditProvider.Limit(null));
        Assert.Equal(200, RecordAuditProvider.Limit("200"));
        Assert.Equal(100, RecordAuditProvider.Limit("9999"));
    }

    [Fact]
    public void Named_roles_stand_beside_the_read_right_and_no_record_gives_no_row()
    {
        Assert.True(RecordAuditProvider.RoleAllows(null, []));                                   // none named: the read right decides alone
        Assert.True(RecordAuditProvider.RoleAllows("""["SystemAdmin", "HelpAuthor"]""", ["helpauthor"]));
        Assert.False(RecordAuditProvider.RoleAllows("""["SystemAdmin"]""", ["HelpAuthor"]));
        Assert.False(RecordAuditProvider.RoleAllows("""["SystemAdmin"]""", []));
        Assert.False(RecordAuditProvider.RoleAllows("not json", ["SystemAdmin"]));                 // fail closed
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-3")]
    public async Task A_request_without_a_record_id_reads_nothing_before_any_service_is_asked(string? id)
    {
        var filters = id is null ? new List<GridFilter>() : [new GridFilter("id", "eq", id)];
        var request = new GridDataRequest(new GridRequest(1, 20, [], filters, null), "en", [], "sara", new Dictionary<string, string?> { ["recordType"] = "help.article" });
        var (items, total) = await new RecordAuditProvider(null!).QueryAsync(request, CancellationToken.None);
        Assert.Empty(items);
        Assert.Equal(0, total);
    }
}
