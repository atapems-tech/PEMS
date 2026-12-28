using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-767: one small container of each kind (model, flow, screen, module) in an in-memory database, with forms inside, as the product stores its definitions. Synthetic definitions only.
/// </summary>
public sealed class HeldMemberWorld
{
    public const string User = "tester";
    private const string Title = """{"en":"Desk","fa":"میز"}""";
    private readonly string _database = "held-" + Guid.NewGuid();
    public IMemoryCache Cache { get; } = new MemoryCache(new MemoryCacheOptions());

    private sealed class AnyKind(string key) : IDefinitionPart
    {
        public string Key => key;
        public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits) => [];
        public IReadOnlyList<DefinitionRef> References(string payloadJson)
            => key == "page" && (string?)(JsonNode.Parse(payloadJson) as JsonObject)?["form"] is { } form ? [new DefinitionRef("form", form, "form")] : [];
    }

    public static readonly IDefinitionPart[] Kinds =
        [new FormDefinitionPart(), .. new[] { "page", "permission-set", "menu", "workflow", "model", "screen", "module", "component" }.Select(k => new AnyKind(k))];

    public static string Form(string en) => DefinitionTestWorld.Form.Replace("\"en\":\"Item\"", $"\"en\":\"{en}\"", StringComparison.Ordinal);

    public static JsonObject Member(string payload, string en = "Desk form", string fa = "فرم میز")
        => new() { ["version"] = 1, ["title"] = new JsonObject { ["en"] = en, ["fa"] = fa }, ["payload"] = JsonNode.Parse(payload) };

    private static JsonObject Forms(string prefix) => new() { [prefix + ".new"] = Member(Form("New")), [prefix + ".edit"] = Member(Form("Edit"), "Edit form", "فرم ویرایش") };

    /// <summary>A screen that says nothing of itself: it is never served as itself.</summary>
    public static JsonObject Screen() => new()
    {
        ["screen"] = new JsonObject { ["module"] = "desk", ["slug"] = "board" },
        ["pages"] = new JsonObject { ["desk-board"] = Member("""{"layout":"list-page","form":"board.new"}""", "Board", "تابلو") }, ["forms"] = Forms("board"),
    };

    /// <summary>A model with forms; its head has the name of its row.</summary>
    public static JsonObject Model(string slug = "item") => new()
    {
        ["model"] = new JsonObject { ["module"] = "desk", ["slug"] = slug, ["titleField"] = "name" },
        ["fields"] = JsonNode.Parse("""[{"slug":"name","type":"text","title":{"en":"Name","fa":"نام"}}]"""), ["forms"] = Forms(slug),
    };

    /// <summary>A module without settings: permissions and forms only.</summary>
    public static JsonObject Module() => new()
    {
        ["permissions"] = new JsonObject { ["desk"] = Member("""{"grants":[{"role":"Viewer","module":"Desk","action":"View"}]}""", "Desk permissions", "دسترسی‌های میز") }, ["forms"] = Forms("desk"),
    };

    public static JsonObject Flow() => new()
    {
        ["flow"] = new JsonObject { ["slug"] = "item-flow", ["model"] = "desk.item" },
        ["statuses"] = JsonNode.Parse("""[{"key":"open","label":{"en":"Open","fa":"باز"}}]"""), ["transitions"] = new JsonArray(),
    };

    public static IReadOnlyList<ShippedDefinition> Package() =>
    [
        new("screen", "desk.board", "core", Title, null, Screen().ToJsonString()), new("model", "desk.item", "core", Title, null, Model().ToJsonString()),
        new("model", "desk.task", "core", Title, null, Model("task").ToJsonString()), new("module", "desk", "core", Title, null, Module().ToJsonString()),
        new("flow", "desk.item", "core", Title, null, Flow().ToJsonString()),
    ];

    /// <summary>The services of one request over the world's database.</summary>
    public sealed record Request(DefinitionService Definitions, DefinitionStore Store, PEMSDbContext Db, DefinitionImpactService Impact, DefinitionWorkbench Workbench, DefinitionDesigner Designer)
    {
        public async Task<DefinitionSummary> RowAsync(string kind, string key) => (await Definitions.FindAsync("core", kind, key))!;

        /// <summary>The payload of the open draft of a row, or null.</summary>
        public async Task<JsonObject?> DraftAsync(string kind, string key)
            => await Definitions.GetDraftAsync((await RowAsync(kind, key)).Id) is { Success: true } draft ? (JsonObject)JsonNode.Parse(draft.Value!.PayloadJson)! : null;

        /// <summary>The published payload of a row.</summary>
        public async Task<JsonObject> PublishedAsync(string kind, string key)
            => (JsonObject)JsonNode.Parse((await ServedDefinitions.PublishedAsync(Definitions, await RowAsync(kind, key)))!.PayloadJson)!;

        public ServiceProvider Services() => new ServiceCollection().AddSingleton<IDefinitionService>(Definitions).AddSingleton(Store).AddSingleton(Db).AddSingleton<IDefinitionImpact>(Impact)
            .AddSingleton(Kinds[0]).BuildServiceProvider();

        public async Task<List<Dictionary<string, object?>>> GridAsync(Func<IServiceScopeFactory, IGridDataProvider> provider, string? search, params (string Field, string Value)[] filters)
        {
            var request = new GridDataRequest(new PEMS.Application.Grids.GridRequest(1, 200, [], filters.Select(f => new PEMS.Application.Grids.GridFilter(f.Field, "eq", f.Value)).ToList(), search), "en",
                ["SystemAdmin"], User, new Dictionary<string, string?>());
            return (await provider(Services().GetRequiredService<IServiceScopeFactory>()).QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().ToList();
        }
    }

    public Request New(params IDefinitionsChanged[] changed)
    {
        // the in-memory database has no transactions: a change set runs over it, only its rollback does not
        var db = new PEMSDbContext(new DbContextOptionsBuilder<PEMSDbContext>().UseInMemoryDatabase(_database).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var store = new DefinitionStore(db, Cache);
        var definitions = new DefinitionService(db, Kinds, new DefinitionLimits(), store, changed: changed);
        var impact = new DefinitionImpactService(db, Kinds);
        var workbench = new DefinitionWorkbench(definitions, impact);
        return new Request(definitions, store, db, impact, workbench, new DefinitionDesigner(definitions, new NoTypeChanges()));
    }

    /// <summary>A database with the package.</summary>
    public static async Task<HeldMemberWorld> ShippedAsync()
    {
        var world = new HeldMemberWorld();
        var shipped = await world.New().Definitions.ShipAsync(Package(), "system");
        Assert.True(shipped.Ok, string.Join(" | ", shipped.Problems));
        return world;
    }
}
