using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the code, the cause links and the rights of the model <c>maintenance.failure-mode</c>, and the engine parts it uses (grid <c>searchWords</c> and <c>linkTexts</c>, normalize
/// <c>replace</c>). No database.
/// </summary>
public sealed class FailureModeCatalogShippedTests
{
    [Fact]
    public void The_model_stores_the_code_in_one_form_keeps_the_stored_cause_links_and_asks_its_rights()
    {
        var payload = ShippedDefinitions.Payload("model", "maintenance.failure-mode");
        var type = ModelRecords.Parse("maintenance", "failure-mode", payload.ToJsonString());

        // the code as the stored rows have it: trimmed, upper case, a space becomes an underscore
        Assert.Equal("PUMP_SEAL_LEAK", FieldNormalize.Apply(type.Field("code")!.Normalize, "  pump seal leak "));
        Assert.Null(FieldNormalize.Apply(type.Field("name-fa")!.Normalize, "   "));

        var links = (JsonObject)payload["adopt"]!["columns"]!["causes"]!;
        Assert.Equal("FailureModeCause", links["links"]!.GetValue<string>());
        Assert.Equal("FailureModeId", links["key"]!.GetValue<string>());
        Assert.Equal("FailureCauseId", links["value"]!.GetValue<string>());

        var gates = (JsonObject)payload["gates"]!;
        Assert.Equal("MaintenanceMasterData.Create", gates["create"]!["permission"]!.GetValue<string>());
        Assert.Equal("MaintenanceMasterData.Edit", gates["edit"]!["permission"]!.GetValue<string>());
        Assert.Equal("create", ShippedDefinitions.Payload("action", "failure-mode-create")["parameters"]!["gate"]!.GetValue<string>());
        Assert.Equal("edit", ShippedDefinitions.Payload("action", "failure-mode-edit")["parameters"]!["gate"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("pump no flow", "pump|no|flow")]
    [InlineData("PUMP_NO_FLOW", "pump|no|flow")]
    [InlineData("pump-no-flow", "pump|no|flow")]
    [InlineData("no flow", "no|flow")]
    [InlineData(" - _ ", "")]
    public void The_search_text_is_read_as_words_without_separators_and_case(string text, string words)
        => Assert.Equal(words, string.Join("|", RecordSearchWords.Split(text)));

    [Fact]
    public void A_searched_column_loses_the_same_separators()
    {
        var sql = RecordSearchWords.Bare("[Code]");
        Assert.StartsWith("REPLACE(", sql);
        Assert.Contains("LOWER([Code])", sql);
        Assert.Contains("N'_'", sql);
        Assert.Contains("N'-'", sql);
        Assert.Contains("NCHAR(8204)", sql);
    }

    [Fact]
    public void The_cause_names_of_a_row_are_the_active_linked_causes_in_name_order_with_the_persian_name()
    {
        var values = new Dictionary<int, Dictionary<string, object?>>
        {
            [1] = new() { ["name"] = "Wear", ["name-fa"] = "سایش", ["is-active"] = true },
            [2] = new() { ["name"] = "Corrosion", ["name-fa"] = null, ["is-active"] = true },
            [3] = new() { ["name"] = "Old cause", ["name-fa"] = null, ["is-active"] = false },
        };
        Assert.Equal("Corrosion, Wear / سایش", RecordLinkTexts.Compose([1, 2, 3, 8], values, "name", "name-fa", "is-active"));
        Assert.Equal("", RecordLinkTexts.Compose([], values, "name", "name-fa", "is-active"));

        var errors = new List<DefinitionFieldError>();
        RecordLinkTexts.Check(JsonNode.Parse("""{ "linkTexts": [ { "name": "code", "field": "nope", "model": "x y", "label": "Name", "other": 1 } ] }""") as JsonObject, ["code", "causes"], errors);
        Assert.Contains(errors, e => e.Pointer == "/linkTexts/0/name");
        Assert.Contains(errors, e => e.Pointer == "/linkTexts/0/field");
        Assert.Contains(errors, e => e.Pointer == "/linkTexts/0/model");
        Assert.Contains(errors, e => e.Pointer == "/linkTexts/0/label");   // a field of the model, not a column
        Assert.Contains(errors, e => e.Pointer == "/linkTexts/0/other");
    }

    [Fact]
    public void A_normalize_step_may_replace_a_text()
    {
        var steps = FieldNormalize.Parse(JsonNode.Parse("""["trim", "upper", { "replace": [" ", "_"] }]"""));
        Assert.NotNull(steps);
        Assert.Equal("A_B_C", FieldNormalize.Apply(steps, " a b c "));
        Assert.Null(FieldNormalize.Parse(JsonNode.Parse("""[{ "replace": ["", "_"] }]""")));
        Assert.Null(FieldNormalize.Parse(JsonNode.Parse("""[{ "replace": [" "] }]""")));
    }
}
