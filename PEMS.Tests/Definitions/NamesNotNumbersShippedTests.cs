using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a page tells a record by its name and chooses it, it neither shows nor asks its number; a stored word is a choice of its field, and a
/// form and its step say one limit.</summary>
public sealed class NamesNotNumbersShippedTests
{
    private static string Page(string key) => ShippedDefinitions.Payload("page", key).ToJsonString();

    [Theory]
    [InlineData("authorization-effective-user", "userId")]
    [InlineData("authorization-simulate", "userId")]
    [InlineData("navigation-visibility-user", "userId")]
    [InlineData("knowledge-base", "sourceId")]
    [InlineData("my-work", "recordId")]
    [InlineData("help-history", "id")]
    [InlineData("table-extraction-review", "tableExtractionBatchId")]
    public void A_page_has_no_column_with_the_number_of_a_record(string page, string column)
        => Assert.DoesNotContain($"\"key\":\"{column}\"", Page(page));

    [Fact]
    public void The_simulator_asks_for_the_user_it_chose()
    {
        var page = Page("authorization-simulate");
        Assert.Contains("/d/users-grid", page);
        foreach (var name in new[] { "userId", "resourceName", "actionName", "resourceId" })
            Assert.Contains($"f.{name}=", page);
    }

    [Theory]
    [InlineData("Letter", "/p/letter-details?id={id}")]
    [InlineData("EngineeringDocument", "/p/eng-doc-details?id={id}")]
    public void What_the_search_of_the_knowledge_base_found_opens(string type, string url)
    {
        var page = Page("knowledge-base");
        Assert.Contains($"\"url\":\"{url}\"", page);
        Assert.Contains($"\"{type}\":{{", page);
    }

    [Fact]
    public void The_history_of_an_article_is_opened_from_its_row()
    {
        Assert.Contains("\"/p/help-history?id={id}\"", ShippedDefinitions.ContainerText("model", "help.article"));
        Assert.Contains("/d/help-history-rows?f.id={{params.id|url}}", Page("help-history"));
    }

    [Fact]
    public void Every_decision_on_an_approval_step_is_a_choice_of_its_status()
    {
        var status = ShippedDefinitions.ContainerPayload("model", "correspondence.letter-approval-step")["fields"]!.AsArray().OfType<JsonObject>()
            .Single(f => (string?)f["slug"] == "status");
        Assert.Equal(["Pending", "Approved", "Returned", "Rejected"], status["choices"]!.AsArray().Select(c => (string?)c!["value"]));
    }

    [Fact]
    public void A_form_and_its_step_say_one_limit()
    {
        Assert.Contains("\"maxFileMb\":25", ShippedDefinitions.Payload("action", "eng-doc-upload-attachment").ToJsonString());
        Assert.Contains("\"maxMb\":25", ShippedDefinitions.Payload("form", "eng-doc-upload-attachment").ToJsonString());
    }
}
