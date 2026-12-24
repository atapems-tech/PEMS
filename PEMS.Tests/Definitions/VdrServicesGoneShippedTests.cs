using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2e): light spec tests over the shipped VDR definitions in place of the deleted VDR classes: the related letters of an item (was an operation over the letter service) and the
/// global search of the items (was a search provider class). No database.
/// </summary>
public sealed class VdrServicesGoneShippedTests
{
    [Fact]
    public void The_related_letters_are_a_record_source_over_the_letter_model_read_with_the_item_right()
    {
        var source = ShippedDefinitions.Payload("data-source", "vdr-letters");
        var parameters = source["parameters"]!.AsObject();

        Assert.Equal("record", source["provider"]!.GetValue<string>());
        Assert.Equal("VDR.View", source["permission"]!.GetValue<string>());
        Assert.Equal("correspondence.letter", parameters["recordType"]!.GetValue<string>());
        Assert.Equal("param:id", parameters["where"]!["related-document"]!.GetValue<string>());
        Assert.True(parameters["where"]!["is-active"]!.GetValue<bool>());
        Assert.Equal("VDR.View", parameters["permission"]!.GetValue<string>());   // every reader of the item sees what is related to it, as the operation let them
        Assert.Equal("-letter-date", parameters["sort"]![0]!.GetValue<string>());
        var letter = ShippedDefinitions.Payload("model", "correspondence.letter")["fields"]!.AsArray().Select(f => f!["slug"]!.GetValue<string>()).ToHashSet();
        Assert.All(parameters["fields"]!.AsArray().Select(f => f!.GetValue<string>()), f => Assert.Contains(f, letter));
    }

    [Fact]
    public void The_item_search_names_the_fields_weights_and_vendor_the_search_provider_scored()
    {
        var model = ShippedDefinitions.Load("model", "vdr.item");
        var type = ModelRecords.Parse("vdr", "item", model["payload"]!.ToJsonString());
        var spec = type.Search!;

        Assert.Equal(new[] { "document-number", "vendor.Name", "document-description", "workflow-status", "discipline-code" }, spec.Fields);
        Assert.Equal(new[] { 1.0, 0.8, 0.6, 0.5, 0.5 }, spec.Weights);
        Assert.Equal("document-number", spec.Label);
        Assert.Equal(new[] { "document-description", "vendor.Name", "workflow-status" }, spec.SubLabels);
        Assert.Equal("project", spec.Project);
        Assert.Equal("/VDR/Details/7", RecordSearch.Url(spec, 7));
        var errors = new List<DefinitionFieldError>();
        RecordSearch.Validate(model["payload"]!["search"], type, errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void A_search_refuses_weights_that_do_not_fit_its_fields_and_a_lookup_path_of_no_lookup()
    {
        var payload = ShippedDefinitions.Payload("model", "vdr.item");
        var type = ModelRecords.Parse("vdr", "item", payload.ToJsonString());
        var errors = new List<DefinitionFieldError>();
        RecordSearch.Validate(JsonNode.Parse("""{ "fields": ["document-number", "vendor.Name"], "weights": [1], "url": "/x/{id}" }"""), type, errors);
        RecordSearch.Validate(JsonNode.Parse("""{ "fields": ["document-number", "title.Name"], "url": "/x/{id}" }"""), type, errors);

        Assert.Contains(errors, e => e.Pointer == "/search/weights");
        Assert.Contains(errors, e => e.Pointer == "/search/fields/1");
    }

    private static JsonArray RiskSteps() => ShippedDefinitions.Payload("action", "vendor-recalculate-risk")["parameters"]!["steps"]!.AsArray();

    [Fact]
    public void The_risk_action_counts_with_a_measure_step_and_writes_the_vendor_with_the_edit_right()
    {
        var steps = RiskSteps();
        var measure = steps[0]!.AsObject();
        var update = steps[1]!.AsObject();

        Assert.Equal("record.measure", measure["handler"]!.GetValue<string>());
        Assert.Empty(new RecordMeasureAction(null!).ValidateParameters(measure["parameters"]!.AsObject()));
        Assert.Equal(new[] { "items", "overdue", "closed", "reviewed", "resub" }, new RecordMeasureAction(null!).ReturnedKeys(measure["parameters"]!.AsObject()));
        Assert.Equal("field:id", measure["values"]!["vendorId"]!.GetValue<string>());
        Assert.Equal("entity.update", update["handler"]!.GetValue<string>());
        Assert.Equal("Vendor", update["parameters"]!["entity"]!.GetValue<string>());
        // every count the formula reads is a value of the step before
        foreach (var (name, source) in update["values"]!.AsObject()) Assert.Equal("step:m." + name, source!.GetValue<string>());
    }

    /// <summary>The risk the old service worked out from the counts: 0.4 overdue + 0.4 resubmission + 0.2 not closed, clamped and rounded to 4 digits; Low below 0.25, Medium below 0.55, else High; Unknown without items.</summary>
    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(10, 0, 10, 8, 0)]
    [InlineData(10, 2, 5, 4, 1)]
    [InlineData(10, 3, 4, 6, 3)]
    [InlineData(3, 3, 0, 0, 0)]
    [InlineData(7, 1, 2, 3, 2)]
    [InlineData(5, 5, 0, 5, 5)]
    public void The_risk_formula_of_the_shipped_action_gives_the_score_and_level_the_service_gave(int items, int overdue, int closed, int reviewed, int resub)
    {
        // the old service, line for line
        double? score = null;
        var level = "Unknown";
        if (items > 0)
        {
            var resubRate = reviewed == 0 ? 0 : (double)resub / reviewed;
            score = Math.Round(Math.Clamp(0.4 * ((double)overdue / items) + 0.4 * resubRate + 0.2 * (1 - (double)closed / items), 0, 1), 4);
            level = score < 0.25 ? "Low" : score < 0.55 ? "Medium" : "High";
        }
        var transform = RiskSteps()[1]!["parameters"]!["transform"]!.AsObject();
        object? Run(string property, Dictionary<string, object?> row, Dictionary<string, string?> values)
            => ExpressionCompiler.Compile(transform[property]![0]!["expression"]!.GetValue<string>(), ["row", "values", "user"]).Evaluate(new ExpressionContext(new Dictionary<string, object?>
            { ["row"] = row, ["values"] = values.ToDictionary(v => v.Key, v => (object?)v.Value), ["user"] = new Dictionary<string, object?>() }, DateTime.Today));
        var values = new Dictionary<string, string?> { ["items"] = items.ToString(), ["overdue"] = overdue.ToString(), ["closed"] = closed.ToString(), ["reviewed"] = reviewed.ToString(), ["resub"] = resub.ToString() };

        var got = Run("RiskScore", new(), values);
        if (score is null) Assert.Null(got);
        else Assert.Equal(Math.Round(score.Value, 4), Assert.IsType<double>(got), 6);
        Assert.Equal(level, Run("RiskLevel", new() { ["RiskScore"] = got }, values));
    }

    [Fact]
    public void The_vendor_list_and_the_item_overdue_rule_are_data_and_the_module_has_no_service_class_left()
    {
        // the overdue rule the report, the dashboard and the risk share is the computed column of the item model
        var fields = ShippedDefinitions.Payload("model", "vdr.item")["fields"]!.AsArray().Select(f => f!["slug"]!.GetValue<string>()).ToHashSet();
        Assert.Contains("planned-first-issue-date", fields);
        Assert.Contains("workflow-status", fields);
        var types = typeof(PEMS.Web.Definitions.EngineRegistrations).Assembly.GetTypes().Where(t => t.Namespace == "PEMS.Web.Functions.Vdr");
        Assert.Empty(types);
    }
}
