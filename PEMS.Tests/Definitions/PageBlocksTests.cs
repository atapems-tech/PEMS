using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1385: the inputs permission and showWhen of a block: one list of links, each for who may use it.</summary>
public sealed class PageBlocksTests
{
    private static JsonObject Options() => (JsonObject)JsonNode.Parse("""
        { "blocks": [ { "type": "link", "href": "/f/order-close", "permission": "Order.Close" }, { "type": "link", "href": "/f/order-open", "showWhen": "record.shut == true" }, { "type": "link", "href": "/p/orders" } ] }
        """)!;

    private static async Task<(bool Any, string Links)> KeptAsync(JsonObject options, bool may, bool? shut)
    {
        var record = new Dictionary<string, object?>();
        if (shut is { } value) record["shut"] = value;
        var any = await PageBlocks.KeepShownAsync(options, new ExpressionContext(new Dictionary<string, object?> { ["record"] = record }, DateTime.Now), (permission, _) => Task.FromResult(may && permission == "Order.Close"));
        return (any, string.Join(" ", ((JsonArray)options["blocks"]!).Select(b => (string)b!["href"]!)));
    }

    [Theory]
    [InlineData(true, true, "/f/order-close /f/order-open /p/orders")]
    [InlineData(false, true, "/f/order-open /p/orders")]
    [InlineData(true, false, "/f/order-close /p/orders")]
    [InlineData(false, null, "/p/orders")]   // no record: nothing holds over it
    public async Task A_link_stays_for_who_has_its_right_and_while_the_record_has_its_condition(bool may, bool? shut, string links)
        => Assert.Equal((true, links), await KeptAsync(Options(), may, shut));

    [Fact]
    public async Task A_part_without_a_block_left_is_not_drawn_and_the_inputs_never_reach_the_page()
    {
        var one = (JsonObject)JsonNode.Parse("""{ "blocks": [ { "type": "link", "href": "/f/order-close", "permission": "Order.Close" } ] }""")!;
        Assert.False((await KeptAsync((JsonObject)one.DeepClone(), false, null)).Any);
        Assert.True((await KeptAsync(one, true, null)).Any);
        Assert.DoesNotContain("Order.Close", one.ToJsonString());
    }

    [Fact]
    public void A_wrong_condition_is_refused_when_the_definition_is_loaded()
    {
        var errors = new List<DefinitionFieldError>();
        PageBlocks.Check(JsonNode.Parse("""{ "blocks": [ { "showWhen": "record. ==" }, { "showWhen": 3 }, { "permission": 1 }, { "showWhen": "record.a == 1", "permission": "A.B" } ] }"""), "/b", errors);
        Assert.Equal(["/b/0/showWhen", "/b/1/showWhen", "/b/2/permission"], errors.Select(e => e.Pointer));
    }
}
