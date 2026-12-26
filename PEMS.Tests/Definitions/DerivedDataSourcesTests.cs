using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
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

    // ---- SCRUM-1424: an old list key after its record type or its source became a model

    private sealed class Everyone : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private static readonly PublishedDefinition[] Models = ShippedDefinitions.All("model")
        .Select(m => new PublishedDefinition("model", m.Key, "core", 1, m.Envelope["payload"]!.ToJsonString(), m.Key, m.Envelope["title"]?.ToJsonString())).ToArray();

    [Fact]
    public async Task An_edited_form_that_names_an_old_choice_list_still_gets_its_choices()
    {
        var store = new DerivedModelStore(new DerivedDataSourceStore(new Store(Models)));
        var form = new ResolvedDefinition(new("form", "edited", "core", 9, "{}", "x"), JsonNode.Parse("""{ "fields": [{ "name": "a", "optionsFrom": "permit-types" }, { "name": "b", "optionsFrom": "permits.permit.permit-type.options" }] }""")!);
        await new FormOptionsHydrator(store, new Everyone(), []).HydrateAsync(form, new("form", "edited", "core", "en", ["Admin"], "someone"));
        var choices = (IReadOnlyDictionary<string, IReadOnlyList<FieldOption>>)form.Hydrated[FormOptionsHydrator.OptionsKey]!;
        Assert.Contains("Hot Work", choices["a"].Select(o => o.Value));
        Assert.Equal(choices["b"].Select(o => o.Value), choices["a"].Select(o => o.Value));
        Assert.Equal("permit-types", (await store.GetPublishedAsync("data-source", "permit-types"))!.Key);
    }

    [Fact]
    public async Task Every_model_that_was_a_record_type_answers_for_its_old_choice_list()
    {
        var store = new DerivedModelStore(new DerivedDataSourceStore(new Store(Models)));
        var converted = Models.Select(m => (m.Key, Old: ConvertedKeys.RecordTypeOf(m.PayloadJson))).Where(m => m.Old is not null).ToList();
        Assert.Contains(converted, m => m.Old == "erm-audit");
        foreach (var (key, old) in converted)
        {
            var list = await store.GetPublishedAsync("data-source", old + "-options");
            Assert.True(list is not null, old + "-options is gone");
            var root = JsonNode.Parse(list!.PayloadJson)!;
            Assert.Equal(("record-options", key), ((string?)root["provider"], (string?)root["parameters"]!["recordType"]));
        }
    }
}
