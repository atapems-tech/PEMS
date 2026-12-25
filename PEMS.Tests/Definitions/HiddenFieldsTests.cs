using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1268: a list and a details view leave out the column and the label of a field the user may not read, not only its value.</summary>
public sealed class HiddenFieldsTests
{
    private const string Model = """{ "fields": [ { "slug": "code", "type": "text" }, { "slug": "price", "type": "number", "read": ["Finance"] }, { "slug": "payer", "type": "lookup", "target": "shop.payer", "read": ["Finance"] } ] }""";
    private const string Grid = """{ "kind": "grid", "provider": "record", "parameters": { "recordType": "shop.order", "fields": ["code", "price"], "as": { "cost": "price", "number": "code" }, "lookups": [ { "name": "payerName", "field": "payer", "label": "name" } ] } }""";
    private const string Page = """
        { "regions": { "content": [
          { "component": "data-grid", "inputs": { "url": "/d/orders?f.code=eq:1", "columns": [ { "key": "code" }, { "key": "price" }, { "key": "cost" }, { "key": "payerName" }, { "key": "_actions", "actions": [] } ] } },
          { "component": "record-view", "bindings": { "record": { "source": "/d/orders" } }, "inputs": { "fields": [ { "key": "number" }, { "key": "price" } ] } },
          { "component": "data-grid", "inputs": { "url": "/d/other", "columns": [ { "key": "price" } ] } } ] } }
        """;

    private static HiddenFields Hidden()
    {
        var store = new StubDefinitionStore(new PublishedDefinition("model", "shop.order", "core", 1, Model, "h1"), new PublishedDefinition("data-source", "orders", "core", 1, Grid, "h2"),
            new PublishedDefinition("data-source", "other", "core", 1, """{ "kind": "grid", "provider": "definitions" }""", "h3"));
        return new HiddenFields(store, new RecordTypeRegistry(store));
    }

    private static async Task<string[][]> KeysAsync(string role)
    {
        var payload = (JsonObject)JsonNode.Parse(Page)!;
        await new HiddenFieldsHydrator(Hidden()).HydrateAsync(new ResolvedDefinition(new PublishedDefinition("page", "orders", "core", 1, Page, "h"), payload), new PipelineRequest("page", "orders", "core", "en", [role]));
        return ((JsonArray)payload["regions"]!["content"]!).Select(i => ((i!["inputs"]!["columns"] ?? i["inputs"]!["fields"]) as JsonArray)!.Select(c => (string)c!["key"]!).ToArray()).ToArray();
    }

    [Fact]
    public async Task A_reader_without_the_role_gets_no_column_and_no_label_of_the_field()
        => Assert.Equal(new[] { new[] { "code", "_actions" }, new[] { "number" }, new[] { "price" } }, await KeysAsync("Staff"));   // the last list reads no record type, so nothing is taken out

    [Fact]
    public async Task A_reader_with_the_role_sees_them_all()
        => Assert.Equal(new[] { 5, 2, 1 }, (await KeysAsync("Finance")).Select(k => k.Length));
}
