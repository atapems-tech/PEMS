using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1302 (SCRUM-1292 parity): a model the engine keeps ("system": true) derives no save, delete or form, and its screens are read-only. Synthetic data only.</summary>
public sealed class ModelSystemTablesTests
{
    private const string Log = """
        { "system": true, "fields": [ { "slug": "note", "type": "text", "maxLength": 100, "title": { "fa": "یادداشت", "en": "Note" } } ] }
        """;

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    private static PublishedDefinition Model(string payload) => new(SlugKinds.Model, "audit.log", "core", 1, payload, "h-" + payload.Length, """{ "fa": "رویداد", "en": "Log" }""");

    [Fact]
    public async Task A_system_model_derives_no_save_delete_or_form()
    {
        var store = new DerivedModelStore(new Store(Model(Log)));
        Assert.Null(await store.GetPublishedAsync("action", "audit.log.save"));
        Assert.Null(await store.GetPublishedAsync("action", "audit.log.delete"));
        Assert.Null(await store.GetPublishedAsync("form", "audit.log"));
        Assert.NotNull(await store.GetPublishedAsync("data-source", "audit.log"));
        // without the flag the same model derives them
        var plain = new DerivedModelStore(new Store(Model(Log.Replace("\"system\": true, ", "", StringComparison.Ordinal))));
        Assert.NotNull(await plain.GetPublishedAsync("action", "audit.log.save"));
        Assert.NotNull(await plain.GetPublishedAsync("form", "audit.log"));
    }

    [Fact]
    public async Task Its_list_and_detail_are_read_only()
    {
        var store = new DerivedModelStore(new Store(Model(Log)));
        var list = JsonNode.Parse((await store.GetPublishedAsync("page", "audit.log"))!.PayloadJson)!["args"]!;
        Assert.Null(list["newUrl"]);
        var actions = list["columns"]!.AsArray().Single(c => (string?)c!["key"] == "_actions")!["actions"]!.AsArray().Select(a => (string?)a!["key"]);
        Assert.Equal(["open"], actions);
        var detail = JsonNode.Parse((await store.GetPublishedAsync("page", "audit.log." + ModelDefaults.DetailSuffix))!.PayloadJson)!["args"]!;
        Assert.Null(detail["editHref"]);
    }

    [Fact]
    public void A_record_action_on_it_is_refused_and_the_flag_is_checked()
    {
        var type = ModelRecords.Parse("audit", "log", Log);
        Assert.True(type.System);
        Assert.False(ModelSystemTables.Refuse(type)!.Ok);
        Assert.Null(ModelSystemTables.Refuse(ModelRecords.Parse("audit", "log", Log.Replace("\"system\": true, ", "", StringComparison.Ordinal))));
        Assert.Empty(new ModelDefinitionKind().Validate(Log, new DefinitionLimits()));
        Assert.Contains(new ModelDefinitionKind().Validate(Log.Replace("\"system\": true,", "\"system\": true, \"rights\": [\"create\"],", StringComparison.Ordinal), new DefinitionLimits()), e => e.Pointer == "/system");
        Assert.Contains(new ModelDefinitionKind().Validate(Log.Replace("\"system\": true", "\"system\": \"yes\"", StringComparison.Ordinal), new DefinitionLimits()), e => e.Pointer == "/system");
    }
}
