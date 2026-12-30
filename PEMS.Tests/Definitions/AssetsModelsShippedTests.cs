using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the calculated values of the mechanical equipment and of the inspections, run over the shipped formulas without a database.
/// </summary>
public sealed class AssetsModelsShippedTests
{
    private static JsonObject Model(string slug) => ShippedDefinitions.Payload("model", "assets." + slug);

    private static JsonObject Parameters(string kind, string key) => (JsonObject)ShippedDefinitions.Payload(kind, key)["parameters"]!;

    [Theory]
    [InlineData(0, 0, "Unclassified")]
    [InlineData(1, 0, "Rotating")]
    [InlineData(0, 1, "Static")]
    public void The_sub_class_of_the_head_follows_the_active_sub_rows(int rotating, int isStatic, string expected)
    {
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
    public void An_inspection_always_belongs_to_an_active_equipment()
    {
        var equipment = Model("inspection")["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "equipment")!;

        Assert.True(equipment["required"]!.GetValue<bool>());
        Assert.True(equipment["mustExist"]!["where"]!["is-active"]!.GetValue<bool>());
    }

    private static object? Evaluate(string expression, string root, Dictionary<string, object?> values)
        => ExpressionCompiler.Compile(expression, new[] { root }).Evaluate(new ExpressionContext(new Dictionary<string, object?> { [root] = values }, DateTime.Today));
}
