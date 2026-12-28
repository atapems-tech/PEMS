using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

public sealed class FormLoaderTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("""{ "model": "Users", "action": "ResetAdmin" }""", false)]
    [InlineData("""{ "steps": [ { "handler": "record.read" } ] }""", false)]
    [InlineData("""{ "recordType": "shop.line" }""", true)]
    [InlineData("""{ "load": { "operation": { "model": "Users", "action": "Get" } } }""", true)]
    public void Only_an_action_that_names_its_record_fills_the_form_from_it(string? parameters, bool names)
        => Assert.Equal(names, FormLoader.NamesRecord(parameters is null ? null : JsonNode.Parse(parameters)!.AsObject()));
}
