using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: what an engine compares with by its code is one of the known codes, so a typed word cannot be saved that nothing will ever find.</summary>
public sealed class MasterDataRulesShippedTests
{
    [Theory]
    [InlineData("maintenance.settings", "preventive-type")]
    [InlineData("maintenance.settings", "run-to-failure-type")]
    [InlineData("assets.classification-rule", "class-code")]
    public void An_unknown_code_is_refused_and_one_that_stands_already_is_let_be(string model, string field)
    {
        Assert.Equal(field, Broken(model, field, "NOPE", stored: "KNOWN", known: 0));
        Assert.Null(Broken(model, field, "KNOWN2", stored: "KNOWN", known: 1));
        Assert.Null(Broken(model, field, "OLD", stored: "OLD", known: 0));   // an old row can still be switched off or changed elsewhere
    }

    [Theory]
    [InlineData("maintenance.evaluation-limit", "status")]
    [InlineData("maintenance.condition-priority", "condition")]
    public void The_result_of_a_reading_is_chosen_from_the_results_an_evaluation_gives(string model, string field)
    {
        var known = Type("reliability.condition-reading").Field("evaluation-status")!.Choices!.Select(c => c.Value);
        var asked = Type(model).Field(field)!;
        Assert.Equal(known, asked.Choices!.Select(c => c.Value));
        Assert.True(asked.Closed);
    }

    [Theory]
    [InlineData("job-plan-add-task", "taskNumber")]
    [InlineData("job-plan-add-skill", "plannedHours")]
    [InlineData("work-order-add-required-skill", "plannedHours")]
    [InlineData("work-order-add-required-material", "requiredQuantity")]
    public void An_amount_of_work_is_more_than_nothing(string form, string field)
        => Assert.True((decimal)Field(form, field)["min"]! > 0);

    [Fact]
    public void A_failure_mode_is_given_its_effect_and_its_consequence_and_the_save_writes_them()
    {
        var map = ShippedDefinitions.Payload("action", "failure-mode-edit")["parameters"]!["map"]!;
        Assert.Equal(("effect", "consequence"), ((string?)map["effectId"], (string?)map["consequenceId"]));
        Assert.All(new[] { "effectId", "consequenceId" }, name => Assert.Equal("select", (string?)Field("failure-mode", name)["kind"]));
    }

    [Theory]
    [InlineData("mmd-activities")]
    [InlineData("mmd-evaluation-profiles")]
    [InlineData("mmd-failure-modes")]
    [InlineData("mmd-pm-templates")]
    [InlineData("mmd-standards")]
    public void A_list_without_a_column_for_the_Persian_name_shows_it_to_a_Persian_reader(string source)
        => Assert.Null(ShippedDefinitions.Payload("data-source", source)["parameters"]!["asStored"]);

    [Fact]
    public void A_control_loop_is_taken_off_with_the_right_that_adds_it()
        => Assert.Equal((string?)ShippedDefinitions.Payload("action", "instrument-assign-control-loop")["permission"],
            (string?)ShippedDefinitions.Payload("action", "instrument-remove-control-loop")["permission"]);

    [Fact]
    public void A_row_of_a_table_is_linked_to_a_chosen_equipment()
        => Assert.Equal(("equipment-options", true), ((string?)Field("table-extraction-confirm-row-manual", "equipmentId")["optionsFrom"],
            (bool)Field("table-extraction-confirm-row-manual", "equipmentId")["searched"]!));

    private static JsonNode Field(string form, string name)
        => ShippedDefinitions.Payload("form", form)["fields"]!.AsArray().Single(f => (string?)f!["name"] == name)!;

    private static RecordModel Type(string key) => ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], ShippedDefinitions.Payload("model", key));

    private static string? Broken(string model, string field, string value, string stored, int known)
    {
        var rule = Type(model).Rules!.Single(r => r.Field == field);
        return RecordRules.Broken([rule], new Dictionary<string, object?> { [field] = value }, new Dictionary<string, IReadOnlyDictionary<string, object?>>(),
            new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>> { [rule] = new Dictionary<string, object?> { ["known"] = known } }, DateTime.Today,
            stored: new Dictionary<string, object?> { [field] = stored })?.Field;
    }
}
