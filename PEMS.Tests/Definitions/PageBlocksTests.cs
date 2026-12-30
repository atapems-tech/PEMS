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

    [Theory]
    [InlineData("close", "/f/order-close /p/orders")]
    [InlineData("hold-running", "/f/order-hold /p/orders")]
    [InlineData("", "/p/orders")]
    public async Task A_link_of_a_step_stays_only_while_the_reader_may_take_that_step(string open, string links)
    {
        var options = (JsonObject)JsonNode.Parse("""
            { "blocks": [ { "href": "/f/order-close", "step": "close" }, { "href": "/f/order-hold", "step": "hold,hold-running" }, { "href": "/p/orders" } ] }
            """)!;

        await PageBlocks.KeepShownAsync(options, new ExpressionContext(new Dictionary<string, object?>(), DateTime.Now), (_, _) => Task.FromResult(true), new Dictionary<string, string?> { [open] = null });

        Assert.Equal(links, string.Join(" ", ((JsonArray)options["blocks"]!).Select(b => (string)b!["href"]!)));
        Assert.DoesNotContain("step", options.ToJsonString());
    }

    [Fact]
    public async Task A_link_whose_steps_are_closed_by_a_rule_alone_stays_with_the_reason()
    {
        var options = (JsonObject)JsonNode.Parse("""
            { "blocks": [ { "href": "/f/order-close", "step": "close" }, { "href": "/f/order-hold", "step": "hold,hold-running" }, { "href": "/f/order-cancel", "step": "cancel" } ] }
            """)!;

        await PageBlocks.KeepShownAsync(options, new ExpressionContext(new Dictionary<string, object?>(), DateTime.Now), (_, _) => Task.FromResult(true),
            new Dictionary<string, string?> { ["close"] = "A run is open.", ["hold"] = "Not yet.", ["hold-running"] = null });

        Assert.Equal(["/f/order-close A run is open.", "/f/order-hold "], ((JsonArray)options["blocks"]!).Select(b => $"{b!["href"]} {b["deniedReason"]}"));
    }

    [Fact]
    public void A_step_is_refused_in_a_part_that_does_not_read_the_open_steps()
    {
        List<string> Pointers(bool readsSteps)
        {
            var errors = new List<DefinitionFieldError>();
            PageBlocks.Check(JsonNode.Parse("""{ "blocks": [ { "step": "close" }, { "step": 3 } ] }"""), "/b", errors, readsSteps);
            return errors.Select(e => e.Pointer).ToList();
        }

        Assert.Equal(["/b/0/step", "/b/1/step"], Pointers(false));
        Assert.Equal(["/b/1/step"], Pointers(true));
    }

    [Fact]
    public void A_step_the_workflow_beside_the_page_does_not_have_is_told_at_its_place()
    {
        SectionedDefinition Given(string kind, string key, string payload) => new(kind, key, payload, null, null, null, "/pages/order-one/payload");
        var page = Given("page", "order-one", """
            { "regions": { "content": [ { "bindings": { "openSteps": { "source": "/d/shop.order.workflow?f.id=1" } }, "inputs": { "blocks": [ { "step": "close" }, { "step": "close, cloze" } ] } } ] } }
            """);
        var flow = Given("flow", "shop.order", """{ "transitions": [ { "slug": "close" } ] }""");

        var error = Assert.Single(StepNames.Problems([page, flow]));

        Assert.Equal("/pages/order-one/payload/regions/content/0/inputs/blocks/1/step", error.Pointer);
        Assert.Contains("'cloze'", error.Message);
        Assert.Empty(StepNames.Problems([page]));   // a workflow that stands elsewhere is not known here; the page tells it in the log
    }

    [Fact]
    public void A_wrong_condition_is_refused_when_the_definition_is_loaded()
    {
        var errors = new List<DefinitionFieldError>();
        PageBlocks.Check(JsonNode.Parse("""{ "blocks": [ { "showWhen": "record. ==" }, { "showWhen": 3 }, { "permission": 1 }, { "showWhen": "record.a == 1", "permission": "A.B" } ] }"""), "/b", errors);
        Assert.Equal(["/b/0/showWhen", "/b/1/showWhen", "/b/2/permission"], errors.Select(e => e.Pointer));
    }
}
