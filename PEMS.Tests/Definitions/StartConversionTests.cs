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

    [Fact]   // SCRUM-1562
    public async Task A_changed_definition_of_the_product_is_served_as_shipped_once_and_the_change_stays_in_the_history()
    {
        await ModuleAsync();
        await PutAsync("model", "desk.task", """{"model":{"slug":"own"}}""");
        await using (var db = Db())
        {
            var def = await db.Definitions.Include(d => d.Versions).SingleAsync(d => d.Key == "desk.task");
            (def.Origin, def.IsCustomized) = (DefinitionOrigin.System, true);
            var shipped = new DefinitionVersion { VersionNumber = 2, Status = DefinitionStatus.Retired, PayloadJson = """{"model":{"slug":"seed"}}""", ContentHash = "x" };
            def.Versions.Add(shipped);
            await db.SaveChangesAsync();
            def.ShippedVersionId = shipped.DefinitionVersionId;
            await db.SaveChangesAsync();
        }

        Assert.True(await RunAsync(new SeedStateStep()));

        var row = await RowAsync("model", "desk.task");
        Assert.Equal("seed", (string?)Served(row)["model"]!["slug"]);
        Assert.False(row!.IsCustomized);
        Assert.Equal([DefinitionStatus.Retired, DefinitionStatus.Published], row.Versions.OrderBy(v => v.VersionNumber).Select(v => v.Status));
        Assert.False(await RunAsync(new SeedStateStep()));   // recorded: a later change stays
    }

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
        await PutAsync("screen", "desk.board", """{"screen":{},"sources":{"rows":{"payload":{"provider":"record","parameters":{"model":"desk-thing"}}}}}""", customized: true);
        await using (var db = Db())
        {
            db.DefinitionGrants.Add(new DefinitionGrant { Kind = "record-type", DefinitionKey = "desk-thing", RoleName = "Viewer", Effect = "deny" });
            db.DefinitionGrants.Add(new DefinitionGrant { Kind = "record-type", DefinitionKey = "desk-thing", RoleName = "Editor", Effect = "allow" });
            await db.SaveChangesAsync();
        }

        await RunAsync();

        Assert.Null(Served(await RowAsync("model", "desk.item"))["model"]!["legacy"]);
        Assert.Equal("desk.item", (string?)Served(await RowAsync("screen", "desk.board"))["sources"]!["rows"]!["payload"]!["parameters"]!["model"]);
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

    private static ShippedDefinition Product(string kind, string key, string payload) => new(kind, key, "core", Title, null, payload);

    [Fact]
    public async Task A_part_that_went_becomes_what_the_product_ships_there_and_own_words_stay()
    {
        const string old = """
            { "list": { "users": { "rows": { "provider": "operation", "model": "Users", "action": "Rows" }, "title": "mine" } },
              "permissions": { "a": { "payload": { "entities": { "Skill": { "key": "Id", "permissions": { "edit": "Everyone" } } } } } },
              "views": { "v": { "content": [ { "component": "nav" }, { "component": "pems-org-chart",
                "inputs": { "treeUrl": "/x/mine", "detailsUrl": "/p/mine", "texts": { "discipline": "Mine", "group": "G" } } } ] } } }
            """;
        const string now = """
            { "list": { "users": { "rows": { "fields": [ "name" ] } } },
              "permissions": { "a": { "payload": { "entities": { "Skill": { "edit": "Skill.Edit" } } } } },
              "views": { "v": { "content": [ { "component": "pems-org-chart", "inputs": { "texts": { "filter": "Theirs", "empty": "None" },
                "tree": { "url": "/x/theirs", "levels": { "team": { "id": "teamId" }, "position": {} } } } } ] } } }
            """;
        await PutAsync("model", "desk.item", old, customized: true);
        await PutAsync("model", "desk.own", old, origin: DefinitionOrigin.Customer);
        await PutAsync("model", "desk.untouched", old);

        await RunAsync([.. MovedWordsStep.All([Product("model", "desk.item", now)])]);

        var read = Served(await RowAsync("model", "desk.item"));
        Assert.Equal("""{"fields":["name"]}""", read["list"]!["users"]!["rows"]!.ToJsonString());
        Assert.Equal("mine", (string?)read["list"]!["users"]!["title"]);
        Assert.Equal("Skill.Edit", (string?)read["permissions"]!["a"]!["payload"]!["entities"]!["Skill"]!["edit"]);
        var chart = Assert.Single(read["views"]!["v"]!["content"]!.AsArray())!["inputs"]!;
        Assert.Equal(("/x/mine", "/p/mine?teamId={teamId}", "teamId"), ((string?)chart["tree"]!["url"],
            (string?)chart["tree"]!["levels"]!["team"]!["itemUrl"], (string?)chart["tree"]!["levels"]!["team"]!["id"]));
        Assert.Equal(("Mine", "None"), ((string?)chart["texts"]!["filter"], (string?)chart["texts"]!["empty"]));
        Assert.Null(chart["treeUrl"]);
        Assert.Null(chart["texts"]!["group"]);
        // the rights of a set the product does not have gave nothing before and give nothing after
        Assert.Null(Served(await RowAsync("model", "desk.own"))["permissions"]!["a"]!["payload"]!["entities"]);
        Assert.NotNull(Served(await RowAsync("model", "desk.untouched"))["list"]!["users"]!["rows"]!["provider"]);
    }

    private static JsonObject Tabled(string payload, List<string> told)
    {
        using var db = new PEMSDbContext(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer("Server=none;Database=none").Options);
        var read = O(payload);
        ModelTablesStep.Read(read, db.Model, told);
        return read;
    }

    [Fact]
    public void A_model_that_adopts_by_its_class_names_the_table_and_its_columns()
    {
        var told = new List<string>();
        var adopt = Tabled("""
            { "storage": { "adopt": { "entity": "Project", "own": ["mine"], "columns": { "title": "ProjectName",
                "state": { "column": "Status", "values": { "open": "Open" } } }, "system": { "created-at": "CreatedDate", "updated-at": null } } },
              "fields": [ { "slug": "title", "type": "text" }, { "slug": "state", "type": "choice" }, { "slug": "start-date", "type": "date" },
                { "slug": "mine", "type": "text" } ] }
            """, told)["storage"]!["adopt"]!;
        Assert.Equal("""{"name":"Projects","key":"ProjectId"}""", adopt["table"]!.ToJsonString());
        Assert.Equal("""{"title":"ProjectName","state":{"column":"Status","values":{"open":"Open"}}}""", adopt["columns"]!.ToJsonString());   // start-date by its name
        Assert.Equal("""{"created-at":"CreatedDate","updated-at":null}""", adopt["system"]!.ToJsonString());
        Assert.Equal("Project", (string?)adopt["entity"]);   // the name in the change log
        Assert.Single(told);
    }

    [Fact]
    public void A_model_that_adopts_by_a_class_that_went_names_its_table_too()
    {
        var told = new List<string>();
        var adopt = Tabled("""
            { "storage": { "adopt": { "entity": "Skill", "columns": { "title": "Name" } } }, "fields": [ { "slug": "title", "type": "text" } ] }
            """, told)["storage"]!["adopt"]!;
        Assert.Equal("""{"name":"Skills","key":"SkillId"}""", adopt["table"]!.ToJsonString());
        Assert.Equal("""{"title":"Name"}""", adopt["columns"]!.ToJsonString());
        Assert.Single(told);
    }

    [Theory]
    [InlineData("""{ "storage": { "adopt": { "entity": "NoSuchClass", "columns": { "title": "Name" } } }, "fields": [ { "slug": "title", "type": "text" } ] }""")]
    [InlineData("""{ "storage": { "adopt": { "entity": "Project", "columns": { "title": "NoSuchColumn" } } }, "fields": [ { "slug": "title", "type": "text" } ] }""")]
    public void An_adoption_that_cannot_be_read_whole_is_told_and_stays_as_it_is(string payload)
    {
        var told = new List<string>();
        Assert.True(JsonNode.DeepEquals(O(payload), Tabled(payload, told)));
        Assert.Single(told);
    }

    [Fact]
    public async Task A_reference_is_a_plain_field_on_its_column_and_only_an_administrator_writes_it()
    {
        await PutAsync("model", "desk.paper", """
            { "storage": { "adopt": { "entity": "Paper", "table": { "name": "Papers", "key": "Id" },
                "columns": { "about": { "id": "RelatedId", "type": "RelatedType", "types": { "desk.ticket": "Ticket" } } } } },
              "fields": [ { "slug": "about", "type": "reference", "targets": ["desk.ticket"], "required": true } ] }
            """, origin: DefinitionOrigin.Customer);
        await PutAsync("model", "desk.file", """{ "fields": [ { "slug": "owner", "type": "reference", "targets": ["desk.ticket"] } ] }""", origin: DefinitionOrigin.Customer);

        await RunAsync(new ModelTablesStep());

        var paper = Served(await RowAsync("model", "desk.paper"));
        Assert.Equal("RelatedId", (string?)paper["storage"]!["adopt"]!["columns"]!["about"]);
        Assert.True(JsonNode.DeepEquals(O("""{ "slug": "about", "type": "number", "write": ["SystemAdmin"] }"""), paper["fields"]![0]));
        // the column of its own holds target/id, which is a text
        Assert.True(JsonNode.DeepEquals(O("""{ "slug": "owner", "type": "text", "maxLength": 160, "write": ["SystemAdmin"] }"""),
            Served(await RowAsync("model", "desk.file"))["fields"]![0]));
    }

    [Fact]
    public void The_stages_of_a_part_become_gates_and_the_own_words_of_the_customer_stay()
    {
        var words = MovedWordsStep.Words.Single(w => w.Key == "gates-of-the-stages").Value;
        var product = O("""
            { "gates": { "plan": {}, "reopening": {}, "actuals": { "permission": "WorkOrder.Edit" } },
              "list": { "x": { "rows": { "computed": [ { "name": "canRemove", "gate": "requirements" }, { "name": "word", "expression": "1" } ] } } } }
            """);
        var lost = new List<string>();

        var read = MovedWord.Read(O("""
            { "gates": { "plan": { "message": "mine" }, "final-approve": {} }, "phaseAccess": { "status": "status" },
              "list": { "x": { "rows": { "phase": { "columns": { "canRemove": "controls:Crew" } }, "computed": [ { "name": "word", "expression": "2" } ] } } },
              "steps": [
                { "handler": "phase.check", "recordType": "work.work-order", "part": "Crew", "action": "Add", "optional": true, "values": { "recordId": "field:workOrderId", "recordRef": "field:code" } },
                { "use": "work.part-check", "with": { "part": "Labor", "action": "Edit", "row": "laborId" } },
                { "handler": "phase.record", "part": "Schedule", "action": "Edit", "audit": "Date={date}", "values": { "recordId": "field:id", "stage": "step:phase.stage" } } ] }
            """), words, product, lost);

        Assert.Equal(("mine", "WorkOrder.Edit"), ((string?)read["gates"]!["plan"]!["message"], (string?)read["gates"]!["actuals"]!["permission"]));
        Assert.Equal("""[{"name":"word","expression":"2"},{"name":"canRemove","gate":"requirements"}]""", read["list"]!["x"]!["rows"]!["computed"]!.ToJsonString());
        var steps = read["steps"]!.AsArray();
        Assert.True(JsonNode.DeepEquals(steps[0], O("""
            { "use": "work.part-check", "with": { "part": "Crew", "action": "Add", "gate": "requirements" }, "when": "not isEmpty(values.workOrderId)", "id": "field:workOrderId", "values": { "row": "field:code" } }
            """)), steps[0]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(steps[1], O("""{ "use": "work.part-check", "with": { "part": "Labor", "action": "Edit", "gate": "actuals" }, "values": { "row": "field:laborId" } }""")), steps[1]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(steps[2], O("""
            { "use": "work.part-note", "with": { "part": "Schedule", "action": "Edit" }, "values": { "stage": "step:phase.running-step", "after": "text:Date={date}" } }
            """)), steps[2]!.ToJsonString());
        Assert.StartsWith("phaseAccess is gone", Assert.Single(lost), StringComparison.Ordinal);   // levels a customer changed are told: the gates of the product hold
    }

    [Theory]
    [InlineData("""{"module":{"slug":"core"},"menu":{"mine":1}}""", """{"module":{"slug":"core"},"menu":{"mine":1},"settings":{"userMenu":["theirs"]}}""")]
    [InlineData("""{"module":{"slug":"core"},"settings":{"userMenu":["mine"]}}""", """{"module":{"slug":"core"},"settings":{"userMenu":["mine"]}}""")]
    [InlineData("""{"module":{"slug":"desk"}}""", """{"module":{"slug":"desk"}}""")]
    public void A_module_that_lacks_the_new_user_menu_gets_it_and_nothing_else(string stored, string read)
        => Assert.Equal(read, MovedWord.Read(O(stored), MovedWordsStep.Words.Single(w => w.Key == "user-menu-of-the-module").Value,
            O("""{"module":{"slug":"core"},"menu":{"theirs":1},"settings":{"userMenu":["theirs"]}}"""), []).ToJsonString());

    [Fact]
    public void A_legend_of_a_chart_says_the_state_of_a_node_beside_its_kind()
        => Assert.Equal("""{"legend":[{"kind":"Team","label":{"en":"Team"}},{"state":"filled","kind":"Position","label":{"en":"Mine"}},{"state":"vacant","kind":"Position","label":{"en":"Free"}}]}""",
            MovedWord.Read(O("""{"legend":[{"kind":"Team","label":{"en":"Team"}},{"kind":"Position-Occupied","label":{"en":"Mine"}},{"kind":"Position-Vacant","label":{"en":"Free"}}]}"""),
                MovedWordsStep.Words.Single(w => w.Key == "state-of-a-chart-node").Value, O("{}"), []).ToJsonString());

    /// <summary>SCRUM-1469: a stored page that uses a component the product has no more could not be saved again.</summary>
    [Fact]
    public void A_part_of_a_page_whose_component_went_goes_and_is_told()
    {
        var lost = new List<string>();
        var read = MovedWord.Read(O("""
            { "content": [ { "id": "a", "component": "calendar" }, { "id": "b", "component": "pems-checklist-card" }, { "id": "c", "component": "data-grid", "inputs": { "view": { "kind": "calendar" } } } ] }
            """), MovedWordsStep.Words.Single(w => w.Key == "components-that-went").Value, null, lost);
        Assert.Equal("c", (string?)Assert.Single(read["content"]!.AsArray())!["id"]);
        Assert.Equal(2, lost.Count);
    }

    [Fact]
    public void Written_rules_of_a_tier_become_the_rows_of_the_product_and_are_told()
    {
        var words = MovedWordsStep.Words.Single(w => w.Key == "rules-are-rows").Value;
        var product = O("""{ "tiers": [ { "name": "EXACT", "do": "fill", "match": { "kind": "equals" }, "rules": { "model": "shop.rule" } } ] }""");
        var lost = new List<string>();

        var read = MovedWord.Read(O("""
            { "tiers": [ { "name": "EXACT", "label": "mine", "do": "suggest", "match": { "kind": "equals" }, "rules": [ { "when": [ "pump" ], "result": "PUMP" } ] } ] }
            """), words, product, lost);

        var tier = read["tiers"]![0]!;
        Assert.Equal(("mine", "suggest", "shop.rule"), ((string?)tier["label"], (string?)tier["do"], (string?)tier["rules"]!["model"]));
        Assert.Contains("pump", Assert.Single(lost), StringComparison.Ordinal);
    }

    /// <summary>SCRUM-1514: what an effect writes is an expression, in the definitions a customer made too; a posted value that is blank still leaves the field.</summary>
    [Theory]
    [InlineData("""{"kind":"set-field","field":"a","value":"Closed"}""", """{"kind":"set-field","field":"a","value":"'Closed'"}""")]
    [InlineData("""{"kind":"set-field","field":"a","value":"now"}""", """{"kind":"set-field","field":"a","value":"now()"}""")]
    [InlineData("""{"kind":"set-field","field":"a","value":"employee"}""", """{"kind":"set-field","field":"a","value":"user.employee"}""")]
    [InlineData("""{"kind":"set-field","field":"a"}""", """{"kind":"set-field","field":"a"}""")]
    [InlineData("""{"kind":"set-field","field":"a","value":"param:why"}""", """{"kind":"set-field","field":"a","when":"!isEmpty(posted.why)","value":"posted.why"}""")]
    [InlineData("""{"kind":"update-records","match":{"id":"param:line"},"set":{"a":"param:why","b":"'x'"}}""",
        """{"kind":"update-records","match":{"id":"param:line"},"set":{"a":"posted.why","b":"'x'"}}""")]
    public void The_values_of_effects_become_expressions(string stored, string read)
        => Assert.True(JsonNode.DeepEquals(O(read), MovedWord.Read(O(stored), MovedWordsStep.Words.Single(w => w.Key == "values-are-expressions").Value, null, [])));

    /// <summary>SCRUM-1514: the lookups, links, fills and resolves of an import that name tables are those of the product again, beside what the customer changed; one the
    /// product does not have stays and is told.</summary>
    [Fact]
    public void An_import_that_names_tables_names_models()
    {
        var words = MovedWordsStep.Words.Single(w => w.Key == "imports-name-models").Value;
        var product = O("""
            { "stage": { "columns": { "code": [ "Code" ] },
                "lookups": { "maker": { "match": [ "name" ], "name": "name", "create": { "values": { "name": "{text}" } } } },
                "links": [ { "model": "desk.note", "unique": [ "code" ], "values": { "code": "{code}" } } ],
                "fill": { "read": [ { "as": "place", "model": "desk.place", "id": "values.place" } ], "set": { "room": "place.room" } } },
              "resolve": { "placeId": { "from": "placeCode", "field": "place", "by": "code" } } }
            """);
        var lost = new List<string>();

        var read = MovedWord.Read(O("""
            { "stage": { "columns": { "code": [ "My code" ] },
                "lookups": { "maker": { "match": [ "name" ], "name": "Name", "create": { "values": { "Name": "{text}" } } }, "mine": { "match": [ "code" ], "code": "Code" } },
                "links": [ { "entity": "Note", "unique": [ "Code" ], "values": { "Code": "{code}" } } ],
                "fill": { "read": [ { "as": "place", "entity": "Place", "id": "values.place" } ], "set": { "room": "place.Room" } } },
              "resolve": { "placeId": { "from": "placeCode", "field": "place", "by": "Code" } } }
            """), words, product, lost);

        var (stage, now) = (read["stage"]!, product["stage"]!);
        Assert.Equal("My code", (string?)stage["columns"]!["code"]![0]);
        Assert.True(JsonNode.DeepEquals(now["lookups"]!["maker"], stage["lookups"]!["maker"]));
        Assert.All(new[] { "links", "fill" }, part => Assert.True(JsonNode.DeepEquals(now[part], stage[part]), part));
        Assert.Equal("code", (string?)read["resolve"]!["placeId"]!["by"]);
        Assert.Equal("Code", (string?)stage["lookups"]!["mine"]!["code"]);
        Assert.Contains("Code", Assert.Single(lost), StringComparison.Ordinal);
    }

    /// <summary>SCRUM-1469: the first words of the components are read once, at the start, and no more at every request.</summary>
    [Theory]
    [InlineData("""{"component":"button","settings":{"type":"submit","opens":"d1"},"inputs":{"label":"Go","skin":"x"}}""", """{"component":"button","settings":{"type":"submit"},"inputs":{"label":"Go"}}""")]
    [InlineData("""{"component":"badge","settings":{"type":"outline"}}""", """{"component":"badge","settings":{"variant":"outline"}}""")]
    [InlineData("""{"component":"badge","settings":{"type":"a","variant":"b"}}""", """{"component":"badge","settings":{"type":"a","variant":"b"}}""")]
    [InlineData("""{"component":"def:mine","inputs":{"type":"minimal"}}""", """{"component":"def:mine","inputs":{"type":"minimal"}}""")]
    [InlineData("""{"component":"def:entity-list","inputs":{"type":"minimal"}}""", """{"component":"def:entity-list","inputs":{"variant":"minimal"}}""")]
    [InlineData("""{"component":"alert","tab":{"key":"a","type":"minimal"}}""", """{"component":"alert","tab":{"key":"a","variant":"minimal"}}""")]
    [InlineData("""{"component":"data-grid","inputs":{"dockLinks":{"to":"x","icons":["plus","","bi-eye","excel"]}}}""", """{"component":"data-grid","inputs":{"dockLinks":{"icons":["bi-plus-lg","","bi-eye","bi-file-earmark-excel"]}}}""")]
    [InlineData("""{"fields":[{"name":"code","owner":"platform"},{"slug":"owner","type":"user"}]}""", """{"fields":[{"name":"code"},{"slug":"owner","type":"user"}]}""")]
    public void The_first_words_of_the_components_become_the_words_of_today(string stored, string read)
        => Assert.Equal(read, MovedWord.Read(O(stored), MovedWordsStep.Words.Single(w => w.Key == "first-words-of-the-components").Value, null, []).ToJsonString());

    [Fact]
    public void Every_word_that_moved_reads_what_has_no_old_word_as_it_is()
        => Assert.Equal("""{"a":{"component":"tabs"}}""",
            MovedWord.Read(O("""{"a":{"component":"tabs"}}"""), MovedWordsStep.Words.SelectMany(w => w.Value), null, [])
            .ToJsonString());

    [Fact]
    public void Every_move_of_the_product_reads_and_names_a_slug_address()
        => Assert.All(MovedKeysStep.All(), step => Assert.StartsWith("x ", step.Read("x core.nothing"), StringComparison.Ordinal));

    [Fact]
    public void The_product_ships_every_new_key_and_no_key_that_moved_or_went()
    {
        using var stream = typeof(MovedKeysStep).Assembly.GetManifestResourceStream("PEMS.Persistence.moved-keys.json")!;
        var moves = JsonNode.Parse(stream)!.AsObject().SelectMany(m => m.Value!.AsObject()).ToList();
        static bool Ships(string key) => ShippedDefinitions.ContainerExists("model", key) || ShippedDefinitions.ContainerExists("screen", key);
        Assert.All(moves, m => Assert.False(Ships(m.Key), m.Key));
        Assert.All(moves.Where(m => m.Value is not null), m => Assert.True(Ships((string)m.Value!), (string)m.Value!));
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
