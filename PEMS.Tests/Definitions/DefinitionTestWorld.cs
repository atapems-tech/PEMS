using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The real service, store and kinds over the in-memory database; one "world" = one database, as many contexts (users) as needed.</summary>
public sealed class DefinitionTestWorld
{
    public const string Form = """{"id":"item","title":{"en":"Item","fa":"مورد"},"action":"/items","fields":[{"name":"tag","label":{"en":"Tag","fa":"تگ"}}],"submitLabel":{"en":"Save","fa":"ذخیره"}}""";

    private readonly string _database = "defs-" + Guid.NewGuid();
    private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());
    public DefinitionLimits Limits { get; init; } = new();

    public PEMSDbContext NewContext() => PemsDbContextFactory.CreateInMemory(_database);

    public (DefinitionService Service, DefinitionStore Store, PEMSDbContext Db) NewService(DefinitionLimits? limits = null)
    {
        var db = NewContext();
        var registry = new PemsComponentRegistry();
        var kinds = new IDefinitionPart[] { new FormDefinitionPart(), new PageDefinitionPart(registry, new ComponentManifestCatalog(registry)) };
        var store = new DefinitionStore(db, _cache);
        return (new DefinitionService(db, kinds, limits ?? Limits, store), store, db);
    }

    public static CreateDefinition CreateForm(string key = "items.new", string? form = null) => Create("form", key, form ?? Form);

    /// <summary>A part made on its own: a screen that holds it, under the same key.</summary>
    public static CreateDefinition Create(string kind, string key, string part) =>
        new("screen", key, "core", """{"en":"Item form","fa":"فرم مورد"}""", null, Holding(kind, key, part), "first");

    /// <summary>Creates and publishes a definition: a part is found by its own key once its screen is published.</summary>
    public static async Task<int> PublishAsync(DefinitionService service, CreateDefinition definition, string user)
    {
        var id = (await service.CreateAsync(definition, user)).Value!.Summary.Id;
        var published = await service.PublishAsync(id, (await service.GetDraftAsync(id)).Value!.Info.Revision, user);
        Assert.True(published.Success, string.Join("; ", published.Errors?.Select(e => $"{e.Pointer} {e.Message}") ?? [published.Code ?? ""]));
        return id;
    }

    /// <summary>The screen of the form items.new.</summary>
    public static string Screen(string? form = null) => Holding("form", "items.new", form ?? Form);

    public static string Holding(string kind, string key, string part) => DefinitionSections.ScreenOf(kind, key, JsonNode.Parse(part)!.AsObject())!.ToJsonString();

    public static string Page(params (string Id, string Component, string Options)[] instances)
    {
        var list = new JsonArray();
        foreach (var (id, component, options) in instances)
        {
            var instance = new JsonObject { ["id"] = id, ["component"] = component, ["options"] = JsonNode.Parse(options) };
            PEMS.UI.Abstractions.ComponentSettings.Split(instance);   // SCRUM-1217: name + settings + inputs
            list.Add(instance);
        }
        return new JsonObject { ["layout"] = "list-page", ["regions"] = new JsonObject { ["main"] = list } }.ToJsonString();
    }
}
