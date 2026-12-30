using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1546: an installation's own copy of a definition beside the product's version: the lines that differ, one taken over, and the reset. Synthetic definitions only.</summary>
public sealed class ProductLinesTests
{
    private const string User = "tester", Own = "core:model:shop.order" + ServedDefinitions.StoredMark;

    private const string Shipped = """
        { "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" }, "maxLength": 20 }, { "slug": "amount", "type": "decimal", "title": { "en": "Amount", "fa": "مبلغ" } } ] }
        """;

    private static async Task ShipAsync(DefinitionStudioTests.World world, string payload)
        => await world.Definitions.ShipAsync([new("model", "shop.order", "core", """{"en":"Order","fa":"سفارش"}""", null, payload)], "system");

    private static async Task RenameAmountAsync(DefinitionStudioTests.World world, string en)
        => Assert.True((await world.Designer.SetTextAsync(Own, "/fields/1/title", en, "جمع", User)).Success);

    private static Task<List<JsonObject>> LinesAsync(DefinitionStudioTests.World world) => world.RowsAsync(new ProductLinesProvider(world.Scopes), [], ("ref", Own));

    [Fact]
    public async Task An_own_copy_takes_a_line_of_a_product_update_and_keeps_its_own_change()
    {
        var world = await DefinitionStudioTests.NewAsync();
        await ShipAsync(world, Shipped);
        Assert.Empty(await LinesAsync(world));                       // nobody changed it
        await RenameAmountAsync(world, "Sum");
        Assert.True((await world.Workbench.PublishAsync(Own, User)).Success);
        await ShipAsync(world, Shipped.Replace("20", "50"));

        var lines = await LinesAsync(world);
        Assert.Equal(["Field › Code › size", "Field › Sum › name"], lines.Select(l => (string)l["title"]!));
        Assert.Single((JsonArray)lines[0]["marks"]!);                // only this one is of the update
        Assert.Empty((JsonArray)lines[1]["marks"]!);
        Assert.True((await world.Designer.TakeOverAsync((string)lines[0]["key"]!, User)).Success);
        var fields = (await world.DraftAsync("model"))["fields"]!;
        Assert.Equal((50, "Sum"), ((int)fields[0]!["maxLength"]!, (string)fields[1]!["title"]!["en"]!));
        Assert.Single(await LinesAsync(world));
        Assert.False((await world.Designer.TakeOverAsync((string)lines[0]["key"]!, User)).Success);   // it is taken already
    }

    [Fact]
    public async Task A_reset_tells_what_is_lost_and_takes_the_open_draft_with_it()
    {
        var world = await DefinitionStudioTests.NewAsync();
        await ShipAsync(world, Shipped);
        await RenameAmountAsync(world, "Sum");
        Assert.True((await world.Workbench.PublishAsync(Own, User)).Success);
        await RenameAmountAsync(world, "Total");
        Assert.Contains("Total", Assert.Single(await world.Designer.ResetSummaryAsync(Own, "en")).Changes);

        var reset = await world.Workbench.ResetToShippedAsync(Own, User);
        Assert.True(reset.Success, reset.Error);
        Assert.Equal(0, Assert.Single(await world.Designer.ResetSummaryAsync(Own, "en")).Count);
        Assert.False((await world.Designer.UndoDraftAsync(Own, User)).Success);                       // no draft is left
        Assert.False((await world.Workbench.ResetToShippedAsync(Own, User)).Success);
    }

    [Fact]
    public void A_new_item_goes_to_its_place_an_order_is_taken_alone_and_an_own_field_is_only_told()
    {
        var own = (JsonObject)JsonNode.Parse("""{ "list": { "all": { "columns": [ "due", "code", "mine" ] } }, "fields": [ { "slug": "code" }, { "slug": "mine" } ] }""")!;
        var product = (JsonObject)JsonNode.Parse("""{ "list": { "all": { "columns": [ "code", { "key": "amount", "width": 90 }, "due" ] } }, "fields": [ { "slug": "code" } ] }""")!;
        var lines = ProductLines.Of(own, product, null, "en");
        Assert.Equal(["/list/all/columns/amount", "/list/all/columns/mine", "/list/all/columns", "/fields/mine"], lines.Select(l => l.Path));
        Assert.Equal([true, true, true, false], lines.Select(l => l.CanTake));

        Assert.True(ProductLines.Take(own, product, "/list/all/columns/amount"));
        Assert.True(ProductLines.Take(own, product, "/list/all/columns"));
        Assert.Equal("""["code",{"key":"amount","width":90},"due","mine"]""", own["list"]!["all"]!["columns"]!.ToJsonString());
        Assert.False(ProductLines.Take(own, product, "/list/gone/columns"));
    }
}
