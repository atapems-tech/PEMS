using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (ERP round 1): the grid provider <c>record-steps</c>, the steps of a fixed list against the value one field of a record holds (a stepper). No database.</summary>
public sealed class RecordStepsProviderTests
{
    private static JsonObject Parameters(string more = """, "field": "stage", "steps": ["A", "B", "C"]""") => JsonNode.Parse($$"""{ "recordType": "shop.order" {{more}} }""")!.AsObject();

    [Fact]
    public void The_parameters_are_checked()
    {
        var provider = new RecordStepsProvider(null!);
        Assert.Equal("record-steps", provider.Key);
        Assert.Empty(provider.ValidateParameters(Parameters()));
        Assert.Empty(provider.ValidateParameters(Parameters(""", "field": "stage", "steps": ["A", { "value": "B", "label": { "fa": "ب", "en": "Bee" } }], "allDone": { "field": "status", "value": "Closed" }""")));
        Assert.Contains(provider.ValidateParameters(Parameters(""", "steps": ["A"]""")), e => e.Pointer == "/field");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "field": "stage" """)), e => e.Pointer == "/steps");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "field": "stage", "steps": []""")), e => e.Pointer == "/steps");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "field": "stage", "steps": ["A", "A"]""")), e => e.Pointer == "/steps");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "field": "stage", "steps": ["A", 5]""")), e => e.Pointer == "/steps/1");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "field": "stage", "steps": [{ "label": { "fa": "ب", "en": "Bee" } }]""")), e => e.Pointer == "/steps/0/value");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "field": "stage", "steps": [{ "value": "B", "label": { "en": "Bee" } }]""")), e => e.Pointer == "/steps/0/label");
        Assert.Contains(provider.ValidateParameters(Parameters(""", "field": "stage", "steps": ["A"], "allDone": { "field": "status" }""")), e => e.Pointer == "/allDone");
    }

    [Fact]
    public void A_step_is_done_before_the_held_value_current_at_it_and_upcoming_after_it()
    {
        var steps = RecordStepsProvider.Steps(JsonNode.Parse("""["A", { "value": "B", "label": { "fa": "ب", "en": "Bee" } }, "C"]"""));

        Assert.Equal(new[] { "A", "B", "C" }, steps.Select(s => s.Value).ToArray());
        Assert.Equal(new[] { "done", "current", "upcoming" }, RecordStepsProvider.States(steps, "B", false));
        Assert.Equal(new[] { "current", "upcoming", "upcoming" }, RecordStepsProvider.States(steps, "A", false));
        Assert.Equal(new[] { "upcoming", "upcoming", "upcoming" }, RecordStepsProvider.States(steps, "Other", false));   // a value that is not a step: nothing is reached
        Assert.Equal(new[] { "upcoming", "upcoming", "upcoming" }, RecordStepsProvider.States(steps, null, false));
        Assert.Equal(new[] { "done", "done", "done" }, RecordStepsProvider.States(steps, "A", true));   // allDone: a closed record
    }

    [Fact]
    public void The_label_is_the_steps_text_in_the_readers_language_then_english_then_the_value()
    {
        var steps = RecordStepsProvider.Steps(JsonNode.Parse("""["A", { "value": "B", "label": { "fa": "ب", "en": "Bee" } }]"""));

        Assert.Equal("A", RecordStepsProvider.Label(steps[0], "fa"));
        Assert.Equal("ب", RecordStepsProvider.Label(steps[1], "fa"));
        Assert.Equal("Bee", RecordStepsProvider.Label(steps[1], "en"));
        Assert.Equal("Bee", RecordStepsProvider.Label(steps[1], "de"));
    }
}
