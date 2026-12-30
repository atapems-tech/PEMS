using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a link or button of a row names only values the rows give; any other would open without its record.</summary>
public sealed class RowAddressesTests
{
    private const string Rows = """{ "provider": "record", "parameters": { "model": "shop.order", "fields": ["number", { "name": "buyer", "hidden": true }], "as": { "orderId": "id" } } }""";

    private static SectionedDefinition Given(string kind, string key, string payload) => new(kind, key, payload, null, null, null, $"/{kind}/{key}/payload");

    private static string[] Refused(string column, string url)
    {
        var page = Given("page", "orders", $$"""{ "args": { "url": "{{url}}", "columns": [ { "key": "number" }, {{column}} ] } }""");
        var later = Given("data-source", "later", """{ "provider": "rows-pipeline", "parameters": { "source": "orders", "stages": [ { "compute": { "late": "true" } } ] } }""");
        return RowAddresses.Problems([page, Given("data-source", "orders", Rows), later, Given("data-source", "made", """{ "provider": "operation" }""")])
            .Select(e => e.Pointer["/page/orders/payload/args/columns/1/".Length..]).ToArray();
    }

    [Theory]
    [InlineData("""{ "href": "/p/order?id={orderId}&no={raw.number}&own={id}&shown={value}" }""", "/d/orders")]
    [InlineData("""{ "href": "/p/order?id={buyer}" }""", "/d/orders", "href")]   // read for the source alone, not sent
    [InlineData("""{ "actions": [ { "url": "/f/pay?id={id}" }, { "url": "/f/pay?id={payId}&page={{params.id}}" } ] }""", "/d/orders?f.x=1", "actions/1/url")]
    [InlineData("""{ "actions": [ { "url": "/a/pay", "values": { "orderId": "{orderId}", "buyer": "{raw.payer}" } } ] }""", "/d/orders", "actions/0/values/buyer")]
    [InlineData("""{ "href": "/p/order?id={orderId}&late={late}&no={no}" }""", "/d/later", "href")]
    [InlineData("""{ "href": "/p/order?id={anything}" }""", "/d/made")]   // its columns come from a class
    [InlineData("""{ "href": "/p/order?id={anything}" }""", "/d/elsewhere")]
    public void An_address_names_values_its_rows_give(string column, string url, params string[] refused)
        => Assert.Equal(refused, Refused(column, url));

    [Fact]
    public void Every_address_of_a_shipped_list_names_values_its_rows_give()
    {
        var containers = DefinitionSections.ContainerKinds.SelectMany(kind => ShippedDefinitions.Keys(kind)
            .Select(key => DefinitionSections.Expand(kind, key, ShippedDefinitions.ContainerPayload(kind, key)).Definitions)).ToList();

        Assert.Empty(containers.SelectMany(RowAddresses.Problems).Select(e => $"{e.Pointer}: {e.Message}"));
        // the same lists over rows without a second name are refused, so their addresses are read
        Assert.NotEmpty(containers.SelectMany(held => RowAddresses.Problems([.. held.Select(d => d.Kind != "data-source" || JsonNode.Parse(d.PayloadJson) is not JsonObject source
            || (source["parameters"] as JsonObject)?.Remove("as") != true ? d : d with { PayloadJson = source.ToJsonString() })])));
    }
}
