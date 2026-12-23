using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, assets): light spec tests over the shipped definitions in place of the deleted mechanical equipment operations and the inspection service: the models parse,
/// their sources and actions pass the check of their engine part, the rules the C# held are data, and the screens read through the models. No database.
/// </summary>
public sealed class AssetsModelsShippedTests
{
    private static JsonObject Model(string slug) => ShippedDefinitions.Payload("model", "assets." + slug);

    private static JsonObject Parameters(string kind, string key) => (JsonObject)ShippedDefinitions.Payload(kind, key)["parameters"]!;

    [Theory]
    [InlineData("mechanical-equipment")]
    [InlineData("rotating-equipment")]
    [InlineData("static-equipment")]
    [InlineData("inspection")]
    public void The_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(ModelRecords.Parse("assets", slug, Model(slug).ToJsonString()).Fields);

    [Fact]
    public void The_module_lists_its_models()
    {
        var models = JsonNode.Parse(File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "module", "core", "assets.json")))!["payload"]!["contents"]!["models"]!.AsArray().Select(m => m!.GetValue<string>()).ToArray();

        foreach (var slug in new[] { "mechanical-equipment", "rotating-equipment", "static-equipment", "inspection" }) Assert.Contains("assets." + slug, models);
    }

    [Fact]
    public void The_mechanical_operations_and_the_inspection_service_are_gone()
    {
        var web = typeof(EngineRegistrations).Assembly;

        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.MechanicalEquipmentFunctions"));
        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.InspectionService"));
        Assert.Null(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly.GetType("PEMS.Application.Interfaces.IInspectionService"));
    }

    [Theory]
    [InlineData("mechanical-equipment-head")]
    [InlineData("mechanical-equipment-rotating")]
    [InlineData("mechanical-equipment-static")]
    [InlineData("equipment-inspections")]
    public void The_record_sources_pass_the_check_of_the_record_grid(string key)
    {
        var payload = ShippedDefinitions.Payload("data-source", key);

        Assert.Equal("record", payload["provider"]!.GetValue<string>());
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters((JsonObject)payload["parameters"]!));
    }

    [Fact]
    public void The_counts_of_the_mechanical_list_are_one_aggregate_with_the_unclassified_rest()
    {
        var payload = ShippedDefinitions.Payload("data-source", "mechanical-equipment-counts");
        var parameters = (JsonObject)payload["parameters"]!;

        Assert.Equal("record-aggregate", payload["provider"]!.GetValue<string>());
        Assert.Empty(new RecordAggregateProvider(null!).ValidateParameters(parameters));
        Assert.Equal(new[] { "total", "rotating", "static", "unclassified" }, parameters["measures"]!.AsArray().Select(m => m!["name"]!.GetValue<string>()).ToArray());
    }

    [Theory]
    [InlineData("mechanical-equipment-classify-rotating", "assets.rotating-equipment", "static-equipment")]
    [InlineData("mechanical-equipment-classify-static", "assets.static-equipment", "rotating-equipment")]
    public void A_sub_class_is_one_row_per_mechanical_equipment_and_refuses_the_other_kind(string action, string model, string other)
    {
        var payload = ShippedDefinitions.Payload("action", action);
        var parameters = (JsonObject)payload["parameters"]!;

        Assert.Equal("record.save", payload["handler"]!.GetValue<string>());
        Assert.Equal(model, parameters["recordType"]!.GetValue<string>());
        Assert.Equal(new[] { "mechanical-equipment" }, parameters["key"]!.AsArray().Select(k => k!.GetValue<string>()).ToArray());
        var rule = ShippedDefinitions.Payload("model", model)["rules"]!["validation"]![0]!;
        Assert.Equal("counts.other > 0", rule["when"]!.GetValue<string>());
        Assert.Equal("assets." + other, rule["counts"]!["other"]!["recordType"]!.GetValue<string>());
        Assert.True(ShippedDefinitions.Exists("form", action), action);
    }

    [Theory]
    [InlineData(0, 0, 0, "Unclassified")]
    [InlineData(1, 0, 0, "Rotating")]
    [InlineData(0, 1, 0, "Static")]
    public void The_sub_class_of_the_head_follows_the_active_sub_rows(int rotating, int isStatic, int unused, string expected)
    {
        _ = unused;
        var expression = Parameters("data-source", "mechanical-equipment-head")["computed"]![0]!["expression"]!.GetValue<string>();
        var row = new Dictionary<string, object?> { ["rotatingCount"] = (double)rotating, ["staticCount"] = (double)isStatic };

        Assert.Equal(expected, Evaluate(expression, "row", row));
    }

    [Theory]
    [InlineData(null, 1d, 9d, "Acceptable")]
    [InlineData(5d, null, null, "Acceptable")]
    [InlineData(5d, 1d, 9d, "Acceptable")]
    [InlineData(0.5d, 1d, 9d, "Warning")]
    [InlineData(9.5d, null, 9d, "Warning")]
    public void The_result_of_a_new_inspection_is_a_warning_only_outside_the_limits(double? value, double? lower, double? upper, string expected)
    {
        var formula = Model("inspection")["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "result")!["formula"]!.GetValue<string>();
        var values = new Dictionary<string, object?> { ["measurement-value"] = value, ["lower-limit"] = lower, ["upper-limit"] = upper };

        Assert.Equal(expected, Evaluate(formula, "values", values));
    }

    [Theory]
    [InlineData(null, 1d, 9d, "Unknown")]
    [InlineData(5d, null, null, "Unknown")]
    [InlineData(5d, 1d, 9d, "Normal")]
    [InlineData(0.5d, 1d, null, "Alert")]
    [InlineData(9.5d, 1d, 9d, "Alert")]
    public void The_condition_of_an_inspection_row_compares_the_value_with_its_limits(double? value, double? lower, double? upper, string expected)
    {
        var expression = Parameters("data-source", "equipment-inspections")["computed"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == "conditionStatus")!["expression"]!.GetValue<string>();
        var row = new Dictionary<string, object?> { ["measurement-value"] = value, ["lower-limit"] = lower, ["upper-limit"] = upper };

        Assert.Equal(expected, Evaluate(expression, "row", row));
    }

    [Theory]
    [InlineData(null, "Unknown")]
    [InlineData(-1, "Overdue")]
    [InlineData(10, "DueSoon")]
    [InlineData(90, "OK")]
    public void The_due_status_of_an_inspection_row_is_overdue_due_within_thirty_days_or_ok(int? days, string expected)
    {
        var today = new DateTime(2026, 6, 15);
        var expression = Parameters("data-source", "equipment-inspections")["computed"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == "dueStatus")!["expression"]!.GetValue<string>();
        var row = new Dictionary<string, object?> { ["next-inspection-date"] = days is int d ? today.AddDays(d).ToString("yyyy-MM-dd") : null };

        Assert.Equal(expected, ExpressionCompiler.Compile(expression, new[] { "row" }).Evaluate(new ExpressionContext(new Dictionary<string, object?> { ["row"] = row }, today)));
    }

    [Fact]
    public void A_new_inspection_is_a_record_create_under_its_permission_on_an_active_equipment()
    {
        var payload = ShippedDefinitions.Payload("action", "inspection-create");
        var equipment = Model("inspection")["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "equipment")!;

        Assert.Equal("record.create", payload["handler"]!.GetValue<string>());
        Assert.Equal("Inspection.Create", payload["permission"]!.GetValue<string>());
        Assert.Equal("assets.inspection", payload["parameters"]!["recordType"]!.GetValue<string>());
        Assert.True(equipment["required"]!.GetValue<bool>());
        Assert.True(equipment["mustExist"]!["where"]!["IsActive"]!.GetValue<bool>());
    }

    [Fact]
    public void The_screens_keep_no_source_or_action_of_the_deleted_operations()
    {
        foreach (var screen in new[] { "mechanical-equipments", "mechanical-equipment-passport", "equipment-passport" })
        {
            var text = ShippedDefinitions.Load("page", screen).ToJsonString();
            Assert.DoesNotContain("\"model\":\"MechanicalEquipment\"", text);
            Assert.DoesNotContain("\"model\":\"Inspection\"", text);
            Assert.DoesNotContain("\"action\":\"Inspections\"", text);
        }
    }

    private static object? Evaluate(string expression, string root, Dictionary<string, object?> values)
        => ExpressionCompiler.Compile(expression, new[] { root }).Evaluate(new ExpressionContext(new Dictionary<string, object?> { [root] = values }, DateTime.Today));
}
