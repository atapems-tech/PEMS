using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1003 (ADR-0017, guideline 10): every text a module ships is in fa and en. A Persian twin field ({x}Fa) needs its English field; a list row fills both; a workflow label comes in both
/// languages; a help article has both. (Texts written as { "fa", "en" } are checked for every kind by the definition store.)</summary>
public sealed class BilingualRuleTests
{
    private const string Category = """
        { "titleField": "title", "fields": [
            { "name": "code", "type": "text", "maxLength": 20, "title": { "fa": "کد", "en": "Code" } },
            { "name": "title", "type": "text", "maxLength": 100, "title": { "fa": "عنوان (انگلیسی)", "en": "Title" } },
            { "name": "titleFa", "type": "text", "maxLength": 100, "title": { "fa": "عنوان", "en": "Title (Persian)" } } ] }
        """;

    [Fact]
    public void A_persian_twin_field_is_found_and_needs_its_english_field()
    {
        Assert.Empty(new RecordTypeKind().Validate(Category, new DefinitionLimits()));
        var type = RecordTypeKind.Parse("tool-loans-tool-category", Category);
        Assert.Equal("titleFa", type.Twin("title")!.Name);
        Assert.Null(type.Twin("code"));
        Assert.Null(type.Twin("titleFa"));
        var orphan = Category.Replace("""{ "name": "title", "type": "text", "maxLength": 100, "title": { "fa": "عنوان (انگلیسی)", "en": "Title" } },""", "").Replace("\"titleField\": \"title\"", "\"titleField\": \"code\"");
        Assert.Contains(new RecordTypeKind().Validate(orphan, new DefinitionLimits()), e => e.Code == "missing-translation" && e.Pointer == "/fields/1/name");
    }

    [Fact]
    public void A_list_row_fills_both_languages_of_a_text()
    {
        var check = (string values) => new ReferenceDataKind().Validate($$"""{ "list": "x", "owner": "platform", "rows": [ { "key": "A", "values": {{values}} } ] }""", new DefinitionLimits());
        Assert.Empty(check("""{ "name": "Hand tools", "nameFa": "ابزار دستی" }"""));
        Assert.Contains(check("""{ "nameFa": "ابزار دستی" }"""), e => e.Code == "missing-translation");
        Assert.Contains(check("""{ "name": "Hand tools", "nameFa": " " }"""), e => e.Code == "missing-translation");
    }

    [Fact]
    public void A_workflow_label_and_stage_name_come_in_both_languages()
    {
        const string wf = """
            { "module": "ToolLoans", "context": "LoanApproval", "name": "Tool loan approval",
              "stages": [ { "key": "requested", "name": "Requested", "nameFa": "درخواست شده", "order": 1, "stageType": "Sequential", "responsibleRole": "ToolLoans.StoreKeeper", "approvalStrategy": "FirstResponse", "isMandatory": true } ],
              "transitions": [ { "from": null, "to": "requested", "action": "Start", "priority": 0 }, { "from": "requested", "to": null, "action": "Approve", "priority": 0, "label": "Approve" } ] }
            """;
        Assert.Contains(new WorkflowDefinitionKind().Validate(wf, new DefinitionLimits()), e => e.Pointer == "/transitions/1/labelFa");
        Assert.Contains(new WorkflowDefinitionKind().Validate(wf.Replace("\"name\": \"Requested\", ", ""), new DefinitionLimits()), e => e.Pointer == "/stages/0/name");
    }
}
