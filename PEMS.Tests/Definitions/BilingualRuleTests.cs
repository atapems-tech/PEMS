using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1003 (ADR-0017, guideline 10): every text a module ships is in fa and en. A list row fills both; a workflow label comes in both
/// languages; a help article has both. (Texts written as { "fa", "en" } are checked for every kind by the definition store.)</summary>
public sealed class BilingualRuleTests
{
    [Fact]
    public void A_list_row_fills_both_languages_of_a_text()
    {
        var check = (string values) => new ReferenceDataKind().Validate($$"""{ "list": "x", "owner": "platform", "rows": [ { "key": "A", "values": {{values}} } ] }""", new DefinitionLimits());
        Assert.Empty(check("""{ "name": "Hand tools", "nameFa": "ابزار دستی" }"""));
        Assert.Contains(check("""{ "nameFa": "ابزار دستی" }"""), e => e.Code == "missing-translation");
        Assert.Contains(check("""{ "name": "Hand tools", "nameFa": " " }"""), e => e.Code == "missing-translation");
    }

    [Fact]
    public void The_titles_of_a_status_and_a_step_of_a_flow_come_in_both_languages()
    {
        const string flow = """
            { "slug": "loan", "model": "loan",
              "statuses": [ { "slug": "requested", "title": { "en": "Requested", "fa": "درخواست شده" }, "initial": true }, { "slug": "lent", "title": { "en": "Lent", "fa": "امانت" }, "final": true } ],
              "transitions": [ { "slug": "lend", "title": { "en": "Lend", "fa": "امانت دادن" }, "from": [ "requested" ], "to": "lent" } ] }
            """;
        IReadOnlyList<string> Errors(string json) => new WorkflowDefinitionKind().Validate(json, new DefinitionLimits()).Select(e => e.Pointer).ToList();
        Assert.Empty(Errors(flow));
        Assert.Contains("/statuses/0/title", Errors(flow.Replace(", \"fa\": \"درخواست شده\"", "", StringComparison.Ordinal)));
        Assert.Contains("/transitions/0/title", Errors(flow.Replace(", \"fa\": \"امانت دادن\"", "", StringComparison.Ordinal)));
    }
}
