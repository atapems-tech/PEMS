using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1496: what a database of an earlier version holds is converted once, at the start: the old kinds into the four, old words and names into
/// those of today, moved keys everywhere. Synthetic definitions only.</summary>
public class StartConversionTests
{
    private const string Title = """{"en":"Desk","fa":"میز"}""";
    private readonly string _database = "conversion-" + Guid.NewGuid();

    private PEMSDbContext Db() => PemsDbContextFactory.CreateInMemory(_database);

    private static JsonObject O(string json) => JsonNode.Parse(json)!.AsObject();

    private async Task PutAsync(string kind, string key, string payload, bool customized = false, string? draft = null, DefinitionOrigin origin = DefinitionOrigin.System)
    {
        await using var db = Db();
        var def = new Definition { Kind = kind, Key = key, TitleJson = Title, Origin = origin, IsCustomized = customized };
        def.Versions.Add(new DefinitionVersion { VersionNumber = 1, Status = DefinitionStatus.Published, PayloadJson = payload, ContentHash = "1" });
        if (draft is not null) def.Versions.Add(new DefinitionVersion { VersionNumber = 2, Status = DefinitionStatus.Draft, PayloadJson = draft, ContentHash = "2" });
        db.Definitions.Add(def);
        await db.SaveChangesAsync();
        def.PublishedVersionId = def.Versions.First().DefinitionVersionId;
        await db.SaveChangesAsync();
    }

    private Task ModuleAsync() => PutAsync("module", "core", """{"module":{"enabled":true}}""");

    private async Task<bool> RunAsync(params ConversionStep[] steps)
    {
        await using var db = Db();
        return await ConversionStep.RunAsync(db, steps.Length > 0 ? steps : [new FourKindsStep()], null);
    }

    private async Task<Definition?> RowAsync(string kind, string key)
    {
        await using var db = Db();
        return await db.Definitions.Include(d => d.Versions).FirstOrDefaultAsync(d => d.Kind == kind && d.Key == key);
    }

    private static JsonObject Served(Definition? row) => O(row!.Versions.Single(v => v.DefinitionVersionId == row.PublishedVersionId).PayloadJson);

    [Fact]
    public async Task A_page_of_a_customer_becomes_a_screen_that_holds_it_with_its_draft()
    {
        await ModuleAsync();
        await PutAsync("page", "my-page", """{"layout":"form-page","regions":{"actions":[{"component":"button"}]}}""", draft: """{"layout":"list-page","regions":{}}""",
            origin: DefinitionOrigin.Customer);

        Assert.True(await RunAsync());

        var screen = await RowAsync("screen", "my-page");
        var page = Served(screen)["pages"]!["my-page"]!;
        Assert.Equal("list-page", (string?)page["payload"]!["layout"]);
        Assert.NotNull(page["payload"]!["regions"]!["footer"]);
        Assert.Equal("Desk", (string?)page["title"]!["en"]);
        Assert.Single(screen!.Versions, v => v.Status == DefinitionStatus.Draft);
        var old = await RowAsync("page", "my-page");
        Assert.Null(old!.PublishedVersionId);
        Assert.Equal(2, old.Versions.Count);   // nothing is deleted
    }

    [Fact]
    public async Task An_untouched_row_of_the_product_is_only_taken_out_of_publication()
    {
        await ModuleAsync();
        await PutAsync("form", "their-form", """{"fields":[]}""");
        await RunAsync();
        Assert.Null((await RowAsync("form", "their-form"))!.PublishedVersionId);
        Assert.Null(await RowAsync("screen", "their-form"));
    }

    [Fact]
    public async Task Rights_of_a_customer_go_into_the_module_of_their_name_else_into_core()
    {
        await ModuleAsync();
        await PutAsync("permission-set", "shop-rights", """{"grants":[],"matrix":{"Shop":["Editor"]}}""", origin: DefinitionOrigin.Customer);
        await RunAsync();
        var module = await RowAsync("module", "core");
        Assert.True(module!.IsCustomized);
        Assert.Equal("""{"grants":[]}""", Served(module)["permissions"]!["shop-rights"]!["payload"]!.ToJsonString());
    }

    [Fact]
    public async Task A_changed_model_loses_its_old_names_and_what_names_them_gets_the_new_ones()
    {
        await ModuleAsync();
        await PutAsync("model", "desk.item", """{"model":{"titleField":"name","legacy":{"recordType":"desk-thing"}},"fields":[{"slug":"name","type":"text"}]}""", customized: true);
        await PutAsync("screen", "desk.board", """{"screen":{},"sources":{"rows":{"payload":{"provider":"record","parameters":{"recordType":"desk-thing"}}}}}""", customized: true);
        await using (var db = Db())
        {
            db.DefinitionGrants.Add(new DefinitionGrant { Kind = "record-type", DefinitionKey = "desk-thing", RoleName = "Viewer", Effect = "deny" });
            db.DefinitionGrants.Add(new DefinitionGrant { Kind = "record-type", DefinitionKey = "desk-thing", RoleName = "Editor", Effect = "allow" });
            await db.SaveChangesAsync();
        }

        await RunAsync();

        Assert.Null(Served(await RowAsync("model", "desk.item"))["model"]!["legacy"]);
        Assert.Equal("desk.item", (string?)Served(await RowAsync("screen", "desk.board"))["sources"]!["rows"]!["payload"]!["parameters"]!["recordType"]);
        await using var now = Db();
        var grants = await now.DefinitionGrants.ToListAsync();
        Assert.Equal(("model", "desk.item"), grants.Where(g => g.Effect == "deny").Select(g => (g.Kind, g.DefinitionKey)).Single());
        Assert.Equal("record-type", grants.Single(g => g.Effect == "allow").Kind);   // it opened nothing, so it opens nothing now
    }

    [Fact]
    public async Task A_step_runs_once_and_a_new_database_has_nothing_to_convert()
    {
        Assert.False(await RunAsync());   // empty: recorded, nothing done
        await PutAsync("page", "late", "{}", origin: DefinitionOrigin.Customer);
        Assert.False(await RunAsync());
        Assert.NotNull((await RowAsync("page", "late"))!.PublishedVersionId);
    }

    [Fact]
    public async Task A_database_older_than_the_version_before_is_refused_as_it_is()
    {
        await PutAsync("page", "my-page", "{}", origin: DefinitionOrigin.Customer);
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync());
        Assert.NotNull((await RowAsync("page", "my-page"))!.PublishedVersionId);
    }

    [Fact]
    public async Task A_moved_key_keeps_its_row_and_every_definition_names_the_new_one()
    {
        await PutAsync("module", "core", """{"contents":{"models":["core.part","core.other"]}}""", customized: true);
        await PutAsync("model", "core.part", """{"model":{"module":"core","slug":"part"},"fields":[]}""");
        await PutAsync("screen", "desk.board", """{"screen":{},"a":["core.part","core.part-list","/core/part/new","core.part.read"]}""", customized: true);
        await PutAsync("model", "core.gone", "{}");

        await RunAsync(new MovedKeysStep("moved", new Dictionary<string, string?> { ["core.part"] = "supply.part", ["core.gone"] = null }));

        Assert.Null(await RowAsync("model", "core.part"));
        Assert.Equal("supply", (string?)Served(await RowAsync("model", "supply.part"))["model"]!["module"]);
        Assert.Equal("""["supply.part","core.part-list","/supply/part/new","supply.part.read"]""", Served(await RowAsync("screen", "desk.board"))["a"]!.ToJsonString());
        Assert.Equal("""["core.other"]""", Served(await RowAsync("module", "core"))["contents"]!["models"]!.ToJsonString());
        Assert.Null((await RowAsync("model", "core.gone"))!.PublishedVersionId);
    }

    [Fact]
    public void Every_move_of_the_product_reads_and_names_a_slug_address()
        => Assert.All(MovedKeysStep.All(), step => Assert.StartsWith("x ", step.Read("x core.nothing"), StringComparison.Ordinal));

    [Fact]
    public void The_product_ships_every_new_key_and_no_key_that_moved_or_went()
    {
        using var stream = typeof(MovedKeysStep).Assembly.GetManifestResourceStream("PEMS.Persistence.moved-keys.json")!;
        var moves = JsonNode.Parse(stream)!.AsObject().SelectMany(m => m.Value!.AsObject()).ToList();
        Assert.All(moves, m => Assert.False(ShippedDefinitions.Exists("model", m.Key), m.Key));
        Assert.All(moves.Where(m => m.Value is not null), m => Assert.True(ShippedDefinitions.Exists("model", (string)m.Value!), (string)m.Value!));
    }

    [Fact]
    public void Words_that_went_are_read_as_those_of_today()
    {
        var lost = new List<string>();
        var read = StoredWords.Read("model", O("""
            { "storage": { "adopt": { "same": ["code"], "columns": { "name": "Title" } } },
              "fields": [ { "slug": "code", "type": "text", "mask": "9" }, { "slug": "name", "type": "text" }, { "slug": "note", "type": "text" } ],
              "pages": { "p": { "payload": { "content": [ { "component": "data-grid" }, { "component": "data-grid", "settings": { "variant": "minimal" } } ] } } },
              "actions": { "a": { "payload": { "handler": "file.export", "parameters": { "title": "x", "format": "pdf" } } } } }
            """), new StoredNames(), lost);
        Assert.Equal("""["note"]""", read["storage"]!["adopt"]!["own"]!.ToJsonString());
        Assert.Null(read["storage"]!["adopt"]!["same"]);
        Assert.Null(read["fields"]![0]!["mask"]);
        var grids = read["pages"]!["p"]!["payload"]!["content"]!;
        Assert.Equal("default", (string?)grids[0]!["settings"]!["variant"]);
        Assert.Equal("content", (string?)grids[1]!["settings"]!["fit"]);
        Assert.Null(read["actions"]!["a"]!["payload"]!["parameters"]!["title"]);
        Assert.Empty(lost);
        StoredWords.Read("flow", O("""{"timers":[{"status":"open","afterHours":4}]}"""), new StoredNames(), lost);
        Assert.Single(lost);
    }

    [Fact]
    public void An_address_of_an_earlier_version_is_the_one_its_module_sent_it_to()
    {
        var names = new StoredNames();
        names.Learn("module", "core", O("""{"routes":{"r":{"payload":{"routes":[{"pattern":"Desk/Details/{id}","target":"/p/desk?id={id}"},{"pattern":"Desk","target":"/desk"}]}}}}"""));
        Assert.Equal("/p/desk?id=5&tab=1", names.Address("/Desk/Details/5?tab=1"));
        Assert.Equal("/desk?a=1", names.Address("/desk?a=1"));
        Assert.Equal("/desks", names.Address("/desks"));
    }
}
