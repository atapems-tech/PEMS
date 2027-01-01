using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

public sealed class FormLoaderTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("""{ "service": "Users", "action": "ResetAdmin" }""", false)]
    [InlineData("""{ "steps": [ { "handler": "record.read" } ] }""", false)]
    [InlineData("""{ "model": "shop.line" }""", true)]
    [InlineData("""{ "load": { "operation": { "service": "Users", "action": "Get" } } }""", true)]
    public void Only_an_action_that_names_its_record_fills_the_form_from_it(string? parameters, bool names)
        => Assert.Equal(names, FormLoader.NamesRecord(parameters is null ? null : JsonNode.Parse(parameters)!.AsObject()));

    [Fact]
    public void A_computed_form_field_opens_with_what_its_expression_gives_for_the_saved_row()
    {
        var computed = JsonNode.Parse("""[{ "name": "source", "expression": "isEmpty(row['module']) ? '' : row['module'] + '|' + row['category']" }]""")!.AsArray();
        string? Opened(string? module) => RecordFormLoader.Computed(new() { ["module"] = module, ["category"] = "change" }, computed)["source"];
        Assert.Equal("moc|change", Opened("moc"));
        Assert.Equal("", Opened(null));
        Assert.Empty(RecordFormLoader.Computed([], null));
    }
}
