using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250: the search of the help articles, who administers them, and the help key of a page. No database.</summary>
public sealed class HelpShippedTests
{
    [Fact]
    public void The_search_finds_published_articles_only_and_names_them_in_the_language_of_the_reader()
    {
        var model = ShippedDefinitions.Load("model", "help.article");
        var type = ModelRecords.Parse("help", "article", model["payload"]!.ToJsonString());
        var spec = type.Search!;

        Assert.Equal("title-fa", spec.LabelIn("fa"));
        Assert.Equal("title", spec.LabelIn("en"));
        Assert.Equal("summary-fa", spec.SubLabelIn("fa"));
        Assert.Equal("summary", spec.SubLabelIn("en"));
        Assert.True(spec.Where!["is-published"]!.GetValue<bool>());
        Assert.Equal("/p/help-article-view?code=a%20b%2Fc", RecordSearch.Url(spec, 7, new Dictionary<string, string> { ["code"] = "a b/c" }));
    }

    [Fact]
    public void The_search_url_may_name_fields_but_only_fields_of_the_record_type()
    {
        var model = ShippedDefinitions.Load("model", "help.article");
        var type = ModelRecords.Parse("help", "article", model["payload"]!.ToJsonString());
        var errors = new List<DefinitionFieldError>();
        RecordSearch.Validate(JsonNode.Parse("""{ "fields": ["title"], "url": "/p/x?code={nope}" }"""), type, errors);
        RecordSearch.Validate(JsonNode.Parse("""{ "fields": ["title"], "label": { "fa": "nope", "en": "title" }, "icon": "x", "url": "/p/x?code={code}" }"""), type, errors);
        Assert.Contains(errors, e => e.Pointer == "/search/url");
        Assert.Contains(errors, e => e.Pointer == "/search/label/fa");
        Assert.Contains(errors, e => e.Pointer == "/search/icon");
    }

    [Fact]
    public void Only_who_writes_articles_reads_the_rows_of_the_administration_page()
    {
        Assert.Equal("help.article.write", ShippedDefinitions.Payload("data-source", "help-articles-rows")["permission"]!.GetValue<string>());
    }

    [Fact]
    public void A_page_names_the_context_key_its_topbar_button_asks_for()
    {
        var page = ShippedDefinitions.Payload("page", "departments");
        Assert.Equal("Departments.Index", page["context"]!.GetValue<string>());
    }
}
