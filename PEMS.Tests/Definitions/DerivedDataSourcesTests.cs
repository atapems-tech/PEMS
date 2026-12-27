using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>The key of an old choice list still answers after the model that took it over.</summary>
public class DerivedDataSourcesTests
{
    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(items.Where(d => d.Kind == kind).ToList());
    }

    private sealed class Everyone : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private static readonly PublishedDefinition[] Models = ShippedDefinitions.All("model")
        .Select(m => new PublishedDefinition("model", m.Key, "core", 1, m.Envelope["payload"]!.ToJsonString(), m.Key, m.Envelope["title"]?.ToJsonString())).ToArray();

    [Fact]
    public async Task An_edited_form_that_names_an_old_choice_list_still_gets_its_choices()
    {
        var store = new DerivedModelStore(new Store(Models));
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
        var store = new DerivedModelStore(new Store(Models));
        var converted = Models.Select(m => (m.Key, Old: ConvertedKeys.RecordTypeOf(m.PayloadJson)))
            .Where(m => m.Old is not null && JsonNode.Parse(Models.Single(x => x.Key == m.Key).PayloadJson)!["access"]?["derived"]?.ToString() != "none").ToList();   // such a model gives no list of its own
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
