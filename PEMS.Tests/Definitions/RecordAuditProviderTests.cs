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

    private static JsonObject Parameters(string more = "") => JsonNode.Parse($$"""{ "model": "help.article" {{more}} }""")!.AsObject();

    [Fact]
    public void The_parameters_are_checked()
    {
        var provider = new RecordAuditProvider(null!);
        Assert.Equal("record-audit", provider.Key);
        Assert.Empty(provider.ValidateParameters(Parameters()));
        Assert.Empty(provider.ValidateParameters(Parameters(""", "also": ["HelpArticleTranslation"], "limit": 100, "roles": ["SystemAdmin", "HelpAuthor"]""")));
        Assert.Contains(provider.ValidateParameters(JsonNode.Parse("{ }")!.AsObject()), e => e.Pointer == "/model");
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
        var from = RecordAuditProvider.From(["HelpArticle", "HelpArticleTranslation"], 42, [], p);
        Assert.Equal(" FROM [dbo].[AuditLogs] WHERE [EntityName] IN (@p0, @p1) AND [EntityKeyValue] = @p2", from);
        Assert.Equal(new object?[] { "HelpArticle", "HelpArticleTranslation", "42" }, p);   // the key is the text the log keeps

        // the third page of 45 rows holds the last five; a page behind them is not read
        Assert.EndsWith(from + " ORDER BY [Timestamp] DESC, [AuditLogId] DESC OFFSET @p3 ROWS FETCH NEXT @p4 ROWS ONLY;",
            RecordAuditProvider.Page(from, new GridRequest(3, 20, [], [], null), 45, p));
        Assert.Equal(new object?[] { 40L, 5L }, p.Skip(3));
        Assert.Null(RecordAuditProvider.Page(from, new GridRequest(4, 20, [], [], null), 45, p));

        Assert.Equal(200, RecordAuditProvider.Limit("200"));
        Assert.Equal(int.MaxValue, RecordAuditProvider.Limit(null));   // no limit named: every row, page by page
    }

    [Fact]
    public void Only_the_rows_that_changed_a_named_column_are_read()
    {
        var p = new List<object?>();
        Assert.EndsWith(" AND ([ChangedFieldsSummary] LIKE @p2 OR [ChangedFieldsSummary] LIKE @p3)", RecordAuditProvider.From(["Letter"], 7, ["ResponseRequired"], p));
        Assert.Equal(new object?[] { "Letter", "7", "ResponseRequired: %", "% | ResponseRequired: %" }, p);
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
    [InlineData("en", "Code: A -> -", "Kind: New item -> Used item | Ready: No -> Yes | Active: Yes -> No\nSecret: changed | Title: x -> y")]
    [InlineData("fa", "کد: A -> -", "نوع: نو -> کارکرده | آماده: خیر -> بله | فعال: بله -> خیر\nراز: تغییر کرد | عنوان: x -> y")]
    public async Task Kept_changes_are_said_with_the_titles_and_labels_of_the_reader(string culture, string adopted, string own)
    {
        static async Task<object?> SaidAsync(RecordModel type, string kept, string culture)
        {
            var row = new Dictionary<string, object?> { ["changes"] = kept };
            await RecordChangeTexts.ApplyAsync(null!, null!, type, [row], "changes", "changesText", [], "sara", culture, CancellationToken.None);
            Assert.Equal(kept, row["changes"]);   // what is kept stays as it is
            return row["changesText"];
        }
        var item = ModelRecords.Parse("wq", "item", """
            { "fields": [
                { "slug": "kind", "type": "choice", "title": { "fa": "نوع", "en": "Kind" }, "choices": [
                    { "slug": "new", "title": { "fa": "نو", "en": "New item" } }, { "slug": "used", "title": { "fa": "کارکرده", "en": "Used item" } } ] },
                { "slug": "ready", "type": "bool", "title": { "fa": "آماده", "en": "Ready" } },
                { "slug": "secret", "type": "text", "title": { "fa": "راز", "en": "Secret" } } ] }
            """);

        Assert.Equal(adopted, await SaidAsync(ModelRecords.Parse("help", "article", Article), "Code: A -> null", culture));
        // the title of a side table's column is the standard one
        Assert.Equal(own, await SaidAsync(item, "kind: new -> used | ready: False -> True | is-active: True -> False\nsecret: [changed] | Title: x -> y", culture));
        Assert.Equal("2 tag(s): P-1, P-2", await SaidAsync(item, "2 tag(s): P-1, P-2", culture));   // no list of changes: as it is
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
        var request = new GridDataRequest(new GridRequest(1, 20, [], filters, null), "en", [], "sara", new Dictionary<string, string?> { ["model"] = "help.article" });
        var (items, total) = await new RecordAuditProvider(null!).QueryAsync(request, CancellationToken.None);
        Assert.Empty(items);
        Assert.Equal(0, total);
    }
}
