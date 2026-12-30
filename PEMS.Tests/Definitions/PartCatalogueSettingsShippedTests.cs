using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the shipped settings of the part catalogue: one row, open to the administrator of the catalogue only, and the checks of the numbering method and format. No database.
/// </summary>
public sealed class PartCatalogueSettingsShippedTests
{
    private const string Method = "part-no-generation-method", Format = "part-no-format";
    private static JsonObject Model => (JsonObject)ShippedDefinitions.Payload("model", "part-catalogue.settings");

    private static List<string> Refusals(string? method, string? format)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal) { [Method] = method, [Format] = format };
        var context = new ExpressionContext(new Dictionary<string, object?> { ["values"] = values }, DateTime.Now);
        return Model["rules"]!.AsArray()
            .Where(r => ExpressionCompiler.Compile(r!["when"]!.GetValue<string>(), ["values"]).EvaluateCondition(context))
            .Select(r => r!["message"]!["en"]!.GetValue<string>()).ToList();
    }

    [Fact]
    public void The_settings_are_one_row_of_the_stored_table_for_the_administrator_only()
    {
        var type = ModelRecords.Parse("part-catalogue", "settings", Model.ToJsonString());
        Assert.True(type.Singleton);
        Assert.Equal("PartCatalogueSettings", Model["adopt"]!["table"]!["name"]!.GetValue<string>());
        Assert.DoesNotContain(Model["fields"]!.AsArray(), f => f!["slug"]!.GetValue<string>() == "singleton-key");   // the column fills itself (its default is 1)
        Assert.Equal("PartCatalogue.Admin", Model["gates"]!["admin"]!["permission"]!.GetValue<string>());   // any signed-in user by the model, the admin right by the row rule and the gate of the save
        Assert.Equal("PartCatalogue.Admin", Model["rowAccess"]!["rules"]![0]!["permission"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("MANUAL", null)]
    [InlineData("MANUAL", "PCR-YYYY")]
    [InlineData("API", "PCR-YYYY-NNNN")]
    [InlineData("API", "P#NNN/x_1.2")]
    public void A_valid_method_and_format_pass(string method, string? format)
        => Assert.Empty(Refusals(method, format));

    [Theory]
    [InlineData("AUTO", null, "Choose Manual or API.")]
    [InlineData(null, null, "Choose Manual or API.")]
    [InlineData("MANUAL", "PCR YYYY", "Use only letters, digits and . _ / # - (no spaces).")]
    [InlineData("API", null, "A format is required for automatic generation.")]
    [InlineData("API", "PCR-YYYY-NN", "The format must contain a sequence of at least 3 N characters (e.g. NNNN).")]
    [InlineData("API", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAANNNNNNNNNNN", "Text is too long.")]
    public void A_wrong_method_or_format_is_refused_with_its_text(string? method, string? format, string text)
        => Assert.Equal(new[] { text }, Refusals(method, format));
}
