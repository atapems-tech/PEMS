using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the risk of a vendor, counted from its data requirement items and written by the shipped action; and what the search of a model refuses. No database.
/// </summary>
public sealed class VdrRiskShippedTests
{
    [Fact]
    public void A_search_refuses_weights_that_do_not_fit_its_fields_and_a_lookup_path_of_no_lookup()
    {
        var payload = ShippedDefinitions.Payload("model", "vdr.item");
        var type = ModelRecords.Parse("vdr", "item", payload.ToJsonString());
        var errors = new List<DefinitionFieldError>();
        RecordSearch.Validate(JsonNode.Parse("""{ "fields": ["document-number", "vendor.name"], "weights": [1], "url": "/x/{id}" }"""), type, errors);
        RecordSearch.Validate(JsonNode.Parse("""{ "fields": ["document-number", "title.name"], "url": "/x/{id}" }"""), type, errors);

        Assert.Contains(errors, e => e.Pointer == "/search/weights");
        Assert.Contains(errors, e => e.Pointer == "/search/fields/1");
    }

    private static JsonArray RiskSteps() => ShippedDefinitions.Payload("action", "vendor-recalculate-risk")["parameters"]!["steps"]!.AsArray();

    [Fact]
    public void The_risk_is_written_with_the_edit_right_and_every_count_it_reads_is_given()
    {
        var steps = RiskSteps();
        var measure = steps[0]!.AsObject();
        var update = steps[3]!.AsObject();

        Assert.Equal(new[] { "items", "overdue", "closed", "reviewed", "resub" }, new RecordMeasureAction(null!).ReturnedKeys(measure["parameters"]!.AsObject()));
        Assert.Equal("field:id", measure["values"]!["vendorId"]!.GetValue<string>());
        Assert.Equal(("supply.vendor", "Vendors.Edit"), (update["parameters"]!["model"]!.GetValue<string>(), update["parameters"]!["permission"]!.GetValue<string>()));
        // every count the formula reads is a value of the step before
        foreach (var (name, source) in steps[1]!["values"]!.AsObject()) Assert.Equal("step:m." + name, source!.GetValue<string>());
    }

    /// <summary>0.4 overdue + 0.4 resubmission + 0.2 not closed, clamped and rounded to 4 digits; Low below 0.25, Medium below 0.55, else High; without items Unknown.</summary>
    [Theory]
    [InlineData(0, 0, 0, 0, 0, null, "Unknown")]
    [InlineData(10, 0, 10, 8, 0, 0.0, "Low")]
    [InlineData(10, 2, 5, 4, 1, 0.28, "Medium")]
    [InlineData(10, 3, 4, 6, 3, 0.44, "Medium")]
    [InlineData(3, 3, 0, 0, 0, 0.6, "High")]
    [InlineData(7, 1, 2, 3, 2, 0.4667, "Medium")]
    [InlineData(5, 5, 0, 5, 5, 1.0, "High")]
    public void The_risk_weighs_what_is_late_sent_back_and_still_open(int items, int overdue, int closed, int reviewed, int resub, double? score, string level)
    {
        object? Run(int step, Dictionary<string, object?> values)
            => ExpressionCompiler.Compile(RiskSteps()[step]!["parameters"]!["values"]!["value"]!.GetValue<string>(), ["values"])
                .Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["values"] = values }, DateTime.Today));
        var values = new Dictionary<string, object?> { ["items"] = items.ToString(), ["overdue"] = overdue.ToString(), ["closed"] = closed.ToString(), ["reviewed"] = reviewed.ToString(), ["resub"] = resub.ToString() };

        var got = Run(1, values);
        if (score is null) Assert.Null(got);
        else Assert.Equal(score.Value, Assert.IsType<double>(got), 6);
        Assert.Equal(level, Run(2, new() { ["score"] = got }));
    }
}
