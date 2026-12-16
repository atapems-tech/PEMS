using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1235: a {recordType}-options data source with no stored definition is derived from the record type; a stored one wins.</summary>
public class DerivedDataSourcesTests
{
    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(items.Where(d => d.Kind == kind).ToList());
    }

    private static readonly PublishedDefinition Tool = new("record-type", "tool-loans-tool", "core", 3, "{}", "abc", "{\"en\":\"Tools\",\"fa\":\"ابزارها\"}");

    [Fact]
    public async Task Options_of_a_record_type_are_derived()
    {
        var d = await new DerivedDataSourceStore(new Store(Tool)).GetPublishedAsync("data-source", "tool-loans-tool-options");
        Assert.NotNull(d);
        var root = JsonNode.Parse(d!.PayloadJson)!.AsObject();
        Assert.Equal("provider", (string?)root["kind"]);
        Assert.Equal("record-options", (string?)root["provider"]);
        Assert.Equal("tool-loans-tool", (string?)root["parameters"]!["recordType"]);
        Assert.Equal(Tool.TitleJson, d.TitleJson);
    }

    [Fact]
    public async Task A_stored_data_source_wins()
    {
        var stored = new PublishedDefinition("data-source", "tool-loans-tool-options", "core", 1, "{\"kind\":\"static\",\"items\":[]}", "x");
        Assert.Same(stored, await new DerivedDataSourceStore(new Store(Tool, stored)).GetPublishedAsync("data-source", "tool-loans-tool-options"));
    }

    [Fact]
    public async Task No_record_type_no_data_source()
    {
        var store = new DerivedDataSourceStore(new Store(Tool));
        Assert.Null(await store.GetPublishedAsync("data-source", "missing-options"));
        Assert.Null(await store.GetPublishedAsync("data-source", "tool-loans-tool-grid"));
        Assert.Null(await store.GetPublishedAsync("form", "tool-loans-tool-options"));
        Assert.Empty(await store.ListPublishedAsync("data-source"));
    }
}
