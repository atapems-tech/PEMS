using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (wave 2e): light spec tests over the shipped Help definitions in place of the deleted Help classes. No database.</summary>
public sealed class HelpShippedTests
{
    [Fact]
    public void The_article_search_names_the_fields_weights_languages_and_published_filter_the_search_provider_used()
    {
        var model = ShippedDefinitions.Load("model", "help.article");
        var type = ModelRecords.Parse("help", "article", model["payload"]!.ToJsonString());
        var spec = type.Search!;

        Assert.Equal(new[] { "title", "title-fa", "keywords", "keywords-fa", "summary", "summary-fa" }, spec.Fields);
        Assert.Equal(new[] { 1.0, 1.0, 0.7, 0.7, 0.4, 0.4 }, spec.Weights);   // title 1.0, keywords 0.7, summary 0.4, both languages
        Assert.Equal("title-fa", spec.LabelIn("fa"));
        Assert.Equal("title", spec.LabelIn("en"));
        Assert.Equal("summary-fa", spec.SubLabelIn("fa"));
        Assert.Equal("summary", spec.SubLabelIn("en"));
        Assert.True(spec.Where!["is-published"]!.GetValue<bool>());
        Assert.Equal("bi-life-preserver", spec.Icon);
        Assert.Equal(new[] { "code" }, RecordSearch.UrlFields(spec.Url));
        Assert.Equal("/p/help-article-view?code=a%20b%2Fc", RecordSearch.Url(spec, 7, new Dictionary<string, string> { ["code"] = "a b/c" }));

        var errors = new List<DefinitionFieldError>();
        RecordSearch.Validate(model["payload"]!["search"], type, errors);
        Assert.Empty(errors);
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
    public void The_help_module_holds_its_administration_menu_entry_and_its_old_addresses()
    {
        var item = ShippedDefinitions.ContainerPayload("model", "help.article")["menu"]!;   // the link shows to who may read the rows of its page
        Assert.Equal(("admin.help", "admin.sub.access"), ((string)item["key"]!, (string)item["in"]!));
        Assert.Equal("help-admin", item["page"]!.GetValue<string>());
        Assert.Equal("help.article.write", ShippedDefinitions.Payload("data-source", "help-articles-rows")["permission"]!.GetValue<string>());

        var routes = ShippedDefinitions.Payload("route", "help-old-addresses")["routes"]!.AsArray().Select(r => r!["pattern"]!.GetValue<string>()).ToList();
        Assert.Equal(new[] { "Admin/Help/{*rest}", "Admin/Help/History/{*rest}", "Admin/Help/StandardMatrix/{*rest}", "Help/Article", "Help/Article/{code}", "Help/Category/{id}" }, routes);
        var core = ShippedDefinitions.Payload("route", "legacy-redirects").ToJsonString();
        Assert.DoesNotContain("\"Help/Article\"", core);
        Assert.DoesNotContain("Admin/Help/", core);
    }

    [Fact]
    public void A_page_names_the_context_key_its_topbar_button_asks_for()
    {
        var page = ShippedDefinitions.Payload("page", "departments");
        Assert.Equal("Departments.Index", page["context"]!.GetValue<string>());
    }
}
