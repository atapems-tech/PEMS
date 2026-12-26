using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1427: a rows-pipeline takes the stages of another one in the place it names it. Pure: no database.</summary>
public sealed class ParameterStagesTests
{
    private static JsonNode Parameters(string stages) => JsonNode.Parse($$"""{ "source": "shop-orders", "stages": {{stages}} }""")!;

    [Fact]
    public void The_stages_of_the_named_source_run_in_that_place()
    {
        var own = Parameters("""[ { "where": "row.open" }, { "stages": "order-end" }, { "limit": 5 } ]""");
        Assert.Equal(["order-end"], ParameterSettings.SharedStages(own));

        var filled = ParameterSettings.WithStages(own, _ => (JsonArray)JsonNode.Parse("""[ { "sort": ["-date"] }, { "select": { "id": "id" } } ]""")!);
        Assert.Equal("""[{"where":"row.open"},{"sort":["-date"]},{"select":{"id":"id"}},{"limit":5}]""", filled["stages"]!.ToJsonString());
        Assert.Equal(3, own["stages"]!.AsArray().Count);   // the definition itself stays as it is
    }

    [Theory]
    [InlineData("""{ "stages": "order-end" }""", true)]
    [InlineData("""{ "stages": "Order End" }""", false)]
    [InlineData("""{ "stages": ["order-end"] }""", false)]
    public void The_check_takes_the_key_of_a_source(string stage, bool ok)
        => Assert.Equal(ok, new RowsPipelineProvider(null!).ValidateParameters((JsonObject)Parameters($"[ {stage} ]")).Count == 0);

    [Fact]
    public void Every_shipped_shared_list_is_there_and_shares_none_itself()
    {
        var takes = ShippedDefinitions.All("data-source").SelectMany(d => ParameterSettings.SharedStages(d.Envelope["payload"]!["parameters"]).Select(source => (d.Key, source))).ToList();
        Assert.NotEmpty(takes);
        Assert.Empty(takes.Where(t => ParameterSettings.StagesOf(ShippedDefinitions.Payload("data-source", t.source)) is not { Count: > 0 }));
        Assert.Empty(takes.Where(t => ParameterSettings.SharedStages(ShippedDefinitions.Payload("data-source", t.source)["parameters"]).Count > 0));
    }
}
