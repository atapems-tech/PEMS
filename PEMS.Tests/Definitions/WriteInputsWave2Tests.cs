using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch B; P12, P13, P14, P20, P21, P22, P24): the optional inputs of the record writes and reads, proved on in-memory models through their pure parts:
/// the delete cascade, the upsert, the seeded rows, a step's when and record.read, the bulk action, the notify targets, the other side of a link row and the record object.
/// </summary>
public sealed class WriteInputsWave2Tests
{
    private const string Link = """
        { "fields": [
            { "slug": "source", "type": "lookup", "target": "wq.item", "title": { "fa": "مبدأ", "en": "Source" } },
            { "slug": "target", "type": "lookup", "target": "wq.item", "title": { "fa": "مقصد", "en": "Target" } },
            { "slug": "kind", "type": "text", "title": { "fa": "نوع", "en": "Kind" } },
            { "slug": "order-no", "type": "number", "title": { "fa": "ترتیب", "en": "Order" } } ] }
        """;

    private static RecordType LinkType() => ModelRecords.Parse("wq", "link", Link);

    private static List<string> Pointers(Action<List<DefinitionFieldError>> check)
    {
        var errors = new List<DefinitionFieldError>();
        check(errors);
        return errors.Select(e => e.Pointer).ToList();
    }

    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    // ---------- P12: delete with cascade ----------

    [Fact]
    public void The_cascade_deletes_links_incoming_links_and_side_rows_in_the_order_of_the_list()
    {
        var table = new AdoptedTable("[dbo].[Articles]", new Dictionary<string, string>())
        {
            Links = new Dictionary<string, AdoptedLinks> { ["related"] = new("[dbo].[Related]", "[ArticleId]", "[RelatedId]", true, new Dictionary<string, string>()) },
            Children = new Dictionary<string, AdoptedChild>
            {
                ["title"] = new("[dbo].[Translations]", "[ArticleId]", new Dictionary<string, string> { ["[Lang]"] = "en" }, "[Title]") { Entity = "Translation" },
                ["title-fa"] = new("[dbo].[Translations]", "[ArticleId]", new Dictionary<string, string> { ["[Lang]"] = "fa" }, "[Title]") { Entity = "Translation" },
            },
        };
        var cascade = JsonNode.Parse("""[ { "linksTo": "related" }, { "links": "related" }, { "children": "Translation" }, { "recordType": "wq.visual", "parent": "article" }, { "lookup": "article" } ]""")!.AsArray();
        Assert.Equal(
        [
            "DELETE FROM [dbo].[Related] WHERE [RelatedId] = @p0;",
            "DELETE FROM [dbo].[Related] WHERE [ArticleId] = @p0;",
            "DELETE FROM [dbo].[Translations] WHERE [ArticleId] = @p0;",
        ], RecordCascade.Statements(table, cascade));
        // the lookups a child-model part empties are not "in use"
        Assert.Equal([("wq.visual", "article")], RecordCascade.Covered(cascade));
        // a part the model does not store that way: not set up
        Assert.Null(RecordCascade.Statements(table, JsonNode.Parse("""[ { "links": "nothing" } ]""")!.AsArray()));
        Assert.Null(RecordCascade.Statements(null, JsonNode.Parse("""[ { "children": "Translation" } ]""")!.AsArray()));
        // no cascade: no statement, and the delete runs as before
        Assert.Empty(RecordCascade.Statements(null, [])!);
        Assert.Empty(RecordCascade.Of(Obj("""{ "recordType": "wq.link" }""")));
    }

    [Fact]
    public void The_delete_checks_cascade_and_missing()
    {
        var delete = new RecordDeleteAction(null!);
        Assert.Empty(delete.ValidateParameters(Obj("""{ "recordType": "wq.link", "missing": "ok", "cascade": [ { "links": "related" }, { "recordType": "wq.visual", "parent": "article" }, { "lookup": "article" } ] }""")));
        Assert.Equal(["/missing"], delete.ValidateParameters(Obj("""{ "recordType": "wq.link", "missing": "fine" }""")).Select(e => e.Pointer));
        Assert.Equal(["/cascade/0"], delete.ValidateParameters(Obj("""{ "recordType": "wq.link", "cascade": [ { "rows": "x" } ] }""")).Select(e => e.Pointer));
        Assert.Equal(["/cascade"], delete.ValidateParameters(Obj("""{ "recordType": "wq.link", "deactivate": true, "cascade": [ { "links": "related" } ] }""")).Select(e => e.Pointer));
        Assert.True(RecordCascade.MissingOk(Obj("""{ "missing": "ok" }""")));
        Assert.False(RecordCascade.MissingOk(Obj("""{ "recordType": "wq.link" }""")));
    }

    // ---------- P13: upsert and seeded rows ----------

    [Fact]
    public void An_upsert_finds_the_row_by_the_posted_key_values()
    {
        var p = Obj("""{ "recordType": "wq.link", "key": ["source", "target"], "map": { "from": "source", "to": "target", "kind": "kind" }, "onExisting": "update", "remove": "values.allowed == 'false'" }""");
        Assert.True(RecordUpserts.Has(p));
        Assert.False(RecordUpserts.Has(Obj("""{ "recordType": "wq.link", "map": { "from": "source" } }""")));
        var invocation = new ActionInvocation(new Dictionary<string, string?> { ["from"] = "3", ["to"] = "", ["allowed"] = "false" }, "en", [], "sara", p);
        var values = RecordUpserts.KeyValues(LinkType(), p, invocation)!;
        var (sql, parameters) = RecordUpserts.FindSql(LinkType(), ["source", "target"], values);
        Assert.Equal("SELECT TOP (1) [id] FROM [wq].[link] WITH (UPDLOCK, HOLDLOCK) WHERE [source] = @p0 AND [target] IS NULL ORDER BY [id];", sql);
        Assert.Equal(new object?[] { 3 }, parameters);
        Assert.Null(RecordUpserts.KeyValues(LinkType(), p, invocation with { Values = new Dictionary<string, string?> { ["from"] = "abc" } }));   // a key value that does not fit
        // remove: an expression over the posted values
        Assert.True(RecordUpserts.Removes(invocation));
        Assert.False(RecordUpserts.Removes(invocation with { Values = new Dictionary<string, string?> { ["allowed"] = "true" } }));
        var delete = RecordUpserts.ForDelete(invocation with { Parameters = Obj("""{ "recordType": "wq.link", "key": ["source"], "gate": "edit", "map": { "from": "source" } }""") }, 9);
        Assert.Equal("9", delete.Values["id"]);
        Assert.Equal("""{"recordType":"wq.link","missing":"ok","gate":"edit"}""", delete.Parameters!.ToJsonString());
        Assert.Equal("This already exists.", RecordUpserts.ExistsMessage(p).Texts["en"]);
    }

    [Fact]
    public void The_save_checks_the_upsert_inputs()
    {
        var save = new RecordSaveAction(null!);
        Assert.Empty(save.ValidateParameters(Obj("""{ "recordType": "wq.link", "key": ["source", "target"], "map": { "from": "source", "to": "target" }, "onExisting": "keep", "existsMessage": { "fa": "هست", "en": "Exists" } }""")));
        Assert.Equal(["/key"], save.ValidateParameters(Obj("""{ "recordType": "wq.link", "key": ["kind"], "map": { "from": "source" } }""")).Select(e => e.Pointer));
        Assert.Equal(["/onExisting"], save.ValidateParameters(Obj("""{ "recordType": "wq.link", "key": ["source"], "map": { "from": "source" }, "onExisting": "merge" }""")).Select(e => e.Pointer));
        Assert.Equal(["/remove"], save.ValidateParameters(Obj("""{ "recordType": "wq.link", "map": { "from": "source" }, "remove": "values.x == 1" }""")).Select(e => e.Pointer));
        Assert.Equal(["/remove"], save.ValidateParameters(Obj("""{ "recordType": "wq.link", "key": ["source"], "map": { "from": "source" }, "remove": "values.x ==" }""")).Select(e => e.Pointer));
    }

    [Fact]
    public void A_create_seeds_rows_in_order_and_every_ordered_pair()
    {
        var p = Obj("""
            { "recordType": "wq.space", "map": { "name": "name" },
              "seed": [ { "recordType": "wq.status", "parent": "space", "as": "todo", "values": { "name": "To Do", "sort-order": 1, "is-default": true } },
                        { "recordType": "wq.status", "parent": "space", "as": "doing", "values": { "name": "Doing", "sort-order": 2 } },
                        { "recordType": "wq.status", "parent": "space", "as": "done", "values": { "name": "Done", "sort-order": 3 } },
                        { "recordType": "wq.type", "parent": "space", "values": { "name": "Task", "first-status": "seed:todo" } } ],
              "seedPairs": { "recordType": "wq.transition", "parent": "space", "of": ["todo", "doing", "done"], "from": "from-status", "to": "to-status" } }
            """);
        Assert.True(RecordSeeds.Has(p));
        Assert.Empty(new RecordCreateAction(null!).ValidateParameters(p));
        var rows = RecordSeeds.Rows(p);
        Assert.Equal(4 + 6, rows.Count);
        Assert.Equal("todo", rows[0].As);
        Assert.Equal("1", rows[0].Values["sort-order"]);
        Assert.Equal("true", rows[0].Values["is-default"]);
        Assert.Equal("seed:todo", rows[3].Values["first-status"]);
        Assert.Equal(["todo>doing", "todo>done", "doing>todo", "doing>done", "done>todo", "done>doing"],
            rows.Skip(4).Select(r => r.Values["from-status"]![5..] + ">" + r.Values["to-status"]![5..]));
        Assert.All(rows.Skip(4), r => Assert.Equal("wq.transition", r.RecordType));
        // a create without the inputs seeds nothing
        Assert.False(RecordSeeds.Has(Obj("""{ "recordType": "wq.space", "map": { "name": "name" } }""")));
        Assert.Empty(RecordSeeds.Rows(Obj("""{ "recordType": "wq.space" }""")));
    }

    [Theory]
    [InlineData(""" "seed": [ { "recordType": "wq.status", "values": { "name": "x" } } ] """, "/seed/0")]
    [InlineData(""" "seed": [ { "recordType": "wq.status", "parent": "space", "values": { "next": "seed:later" } } ] """, "/seed/0/values/next")]
    [InlineData(""" "seed": [ { "recordType": "wq.status", "parent": "space", "as": "a", "values": {} }, { "recordType": "wq.status", "parent": "space", "as": "a", "values": {} } ] """, "/seed/1/as")]
    [InlineData(""" "seedPairs": { "recordType": "wq.transition", "parent": "space", "of": ["a"], "from": "f", "to": "t" } """, "/seedPairs")]
    [InlineData(""" "seedPairs": { "recordType": "wq.transition", "parent": "space", "of": ["a", "b"], "from": "f", "to": "t" } """, "/seedPairs/of")]
    public void A_wrong_seed_is_refused(string input, string pointer)
        => Assert.Contains(pointer, Pointers(e => RecordSeeds.Check(Obj("{ " + input + " }"), e)));

    // ---------- P22: the pair either way round ----------

    [Fact]
    public void A_symmetric_unique_rule_also_asks_the_pair_the_other_way_round()
    {
        var rule = Obj("""{ "fields": ["source", "target"], "symmetric": true }""");
        Assert.Equal(2, RecordWrites.UniqueOrders(rule, [3, 7]).Count);
        Assert.Equal(new object?[] { 7, 3 }, RecordWrites.UniqueOrders(rule, [3, 7])[1]);
        Assert.Single(RecordWrites.UniqueOrders(Obj("""{ "fields": ["source", "target"] }"""), [3, 7]));
        Assert.Single(RecordWrites.UniqueOrders(null, [3]));
        var (sql, parameters) = RecordWrites.UniqueSql(LinkType(), ["source", "target"], [7, 3], null, 5, "sara");
        Assert.Equal("SELECT CASE WHEN EXISTS (SELECT 1 FROM [wq].[link] WHERE [source] = @p0 AND [target] = @p1 AND [id] <> @p2) THEN 1 ELSE 0 END;", sql);
        Assert.Equal(new object?[] { 7, 3, 5 }, parameters);
        var create = new RecordCreateAction(null!);
        Assert.Empty(create.ValidateParameters(Obj("""{ "recordType": "wq.link", "map": { "a": "source" }, "unique": [ { "fields": ["source", "target"], "symmetric": true } ] }""")));
        Assert.Equal(["/unique/0/symmetric"], create.ValidateParameters(Obj("""{ "recordType": "wq.link", "map": { "a": "source" }, "unique": [ { "fields": ["source"], "symmetric": true } ] }""")).Select(e => e.Pointer));
    }

    [Fact]
    public void A_link_row_shows_its_other_side_and_direction()
    {
        Assert.Equal((7, "out"), RecordOtherSide.Of(3, 7, 3));
        Assert.Equal((3, "in"), RecordOtherSide.Of(3, 7, 7));
        Assert.Equal((null, null), RecordOtherSide.Of(3, 7, 9));
        Assert.Equal((null, null), RecordOtherSide.Of(3, 7, null));
        var rows = new List<Dictionary<string, object?>> { new() { ["id"] = 1, ["source"] = 3, ["target"] = 7 }, new() { ["id"] = 2, ["source"] = 8, ["target"] = 3 } };
        var type = RecordOtherSide.Apply(LinkType(), rows, """{ "name": "other", "of": ["source", "target"], "self": "param:id" }""", name => name == "id" ? "3" : null);
        Assert.Equal(7, rows[0]["other"]);
        Assert.Equal("out", rows[0]["direction"]);
        Assert.Equal(8, rows[1]["other"]);
        Assert.Equal("in", rows[1]["direction"]);
        // the lookups read the other column as a lookup of the same target
        Assert.Equal("wq.item", type.Field("other")!.Target);
        // without the input the type and the rows are unchanged
        Assert.Equal(LinkType().Fields.Count, RecordOtherSide.Apply(LinkType(), rows, null, _ => null).Fields.Count);
        Assert.Null(RecordOtherSide.Apply(LinkType(), rows, null, _ => null).Field("other"));
        Assert.Empty(Pointers(e => RecordOtherSide.Check(Obj("""{ "other": { "name": "other", "of": ["source", "target"], "self": "param:id" } }"""), ["source", "target", "kind"], e)));
        Assert.Equal(["/other"], Pointers(e => RecordOtherSide.Check(Obj("""{ "other": { "name": "kind", "of": ["source", "target"], "self": "param:id" } }"""), ["source", "target", "kind"], e)));
        Assert.Equal(["/other"], Pointers(e => RecordOtherSide.Check(Obj("""{ "other": { "name": "other", "of": ["source", "nothing"], "self": "param:id" } }"""), ["source", "target"], e)));
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(Obj("""
            { "recordType": "wq.link", "fields": ["source", "target", "kind"], "other": { "name": "other", "of": ["source", "target"], "self": "param:id" },
              "lookups": [ { "name": "otherTitle", "field": "other", "label": "title", "visibleAs": "otherVisible" } ] }
            """)));
    }

    // ---------- P14: steps ----------

    [Fact]
    public void A_step_with_a_when_runs_only_when_it_holds()
    {
        var posted = new Dictionary<string, string?> { ["id"] = "", ["publish"] = "true" };
        var returned = new Dictionary<string, string?> { ["std.id"] = "12", ["std.article"] = "40", ["std.before.Name"] = "a" };
        Assert.True(StepsAction.Runs(null, posted, returned));
        Assert.True(StepsAction.Runs("values.publish == 'true'", posted, returned));
        Assert.False(StepsAction.Runs("values.publish == 'false'", posted, returned));
        Assert.True(StepsAction.Runs("steps.std.article == '40'", posted, returned));
        Assert.True(StepsAction.Runs("values.id == ''", posted, returned));
        Assert.False(StepsAction.Runs("steps.missing.id == '1'", posted, returned));   // cannot be worked out: skipped, never a refusal
    }

    [Fact]
    public void Record_read_picks_one_row_for_the_steps_after_it()
    {
        var read = new RecordReadAction(null!);
        Assert.Equal("record.read", read.Key);
        Assert.Empty(read.ValidateParameters(Obj("""{ "recordType": "wq.link" }""")));
        var p = Obj("""{ "recordType": "wq.link", "match": { "source": "itemId" }, "where": { "kind": "blocks" }, "order": "order-no", "desc": true }""");
        Assert.Empty(read.ValidateParameters(p));
        Assert.Equal(["/match"], read.ValidateParameters(Obj("""{ "recordType": "wq.link", "order": "order-no" }""")).Select(e => e.Pointer));
        Assert.Equal(["/map"], read.ValidateParameters(Obj("""{ "recordType": "wq.link", "map": { "a": "kind" } }""")).Select(e => e.Pointer));
        var (sql, parameters) = RecordReadAction.PickSql(LinkType(), p, new Dictionary<string, string?> { ["itemId"] = "3" }, [], "sara")!.Value;
        Assert.Equal("SELECT TOP (1) [id] FROM [wq].[link] WHERE [kind] = @p0 AND [source] = @p1 ORDER BY [order-no] DESC, [id] DESC;", sql);
        Assert.Equal(new object?[] { "blocks", 3 }, parameters);
        Assert.Null(RecordReadAction.PickSql(LinkType(), Obj("""{ "recordType": "wq.link", "match": { "nothing": "itemId" } }"""), new Dictionary<string, string?>(), [], "sara"));
    }

    private sealed class Holds(string permission) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? asked, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(asked == permission);
    }

    /// <summary>SCRUM-1250 (ERP round 1): <c>permission</c> of record.read reads the row under the named right in place of the model's read right and row access, and opens nothing without it.</summary>
    [Fact]
    public async Task Record_read_under_a_named_permission_leaves_the_row_access_of_the_model_out()
    {
        var read = new RecordReadAction(null!);
        Assert.Empty(read.ValidateParameters(Obj("""{ "recordType": "wq.link", "permission": "Plan.Create" }""")));
        foreach (var wrong in new[] { "\"plan\"", "\"\"", "true" })
            Assert.Equal(["/permission"], read.ValidateParameters(Obj($$"""{ "recordType": "wq.link", "permission": {{wrong}} }""")).Select(e => e.Pointer));

        var type = LinkType() with { RowAccess = [new RowAccessRule([], null) { Permission = "Link.View" }] };
        using var planner = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Holds("Plan.Create")).BuildServiceProvider();
        using var stranger = new ServiceCollection().AddSingleton<IDefinitionAccess>(new Holds("Other.View")).BuildServiceProvider();
        var under = Obj("""{ "recordType": "wq.link", "permission": "Plan.Create" }""");

        var opened = await RecordReadAction.ReadableAsync(planner, type, under, ["Planner"], default);
        Assert.NotNull(opened);
        Assert.Null(opened.RowAccess);
        Assert.Null(RecordRowAccess.Condition(opened, ["Planner"], "sara", _ => "@p0"));
        Assert.NotNull(type.RowAccess);   // the model itself keeps its rule for every other reader
        Assert.Null(await RecordReadAction.ReadableAsync(stranger, type, under, ["Planner"], default));
    }

    // ---------- P20: bulk ----------

    private const string Bulk = """
        { "ids": "ids", "max": 3, "choose": "action", "actions": { "assign": "tm-assign", "archive": "tm-archive" }, "pass": { "value": "value" },
          "result": { "fa": "{done} انجام شد، {failed} ناموفق: {failedLabels}", "en": "{done} done, {failed} failed: {failedLabels}" }, "unknown": { "fa": "کنش نامعتبر", "en": "Invalid action" } }
        """;

    [Fact]
    public async Task Bulk_runs_the_chosen_action_once_per_row_and_counts_the_answers()
    {
        var calls = new List<string>();
        var bulk = new RecordBulkAction(null!, (key, inner, _) => { calls.Add($"{key}:{inner.Values["id"]}:{inner.Values.GetValueOrDefault("value")}"); return Task.FromResult(inner.Values["id"] != "7"); });
        Assert.Empty(bulk.ValidateParameters(Obj(Bulk)));
        ActionInvocation Post(string ids, string action) => new(new Dictionary<string, string?> { ["ids"] = ids, ["action"] = action, ["value"] = "12", ["other"] = "x" }, "en", [], "sara", Obj(Bulk));

        var mixed = await bulk.ExecuteAsync(Post("3, 7,9,3", "assign"), default);
        Assert.True(mixed.Ok);
        Assert.Equal(["tm-assign:3:12", "tm-assign:7:12", "tm-assign:9:12"], calls);   // each id once, each its own run; one failing row does not stop the others
        Assert.Equal("2", mixed.Returned!["done"]);
        Assert.Equal("1", mixed.Returned["failed"]);
        Assert.Equal("7", mixed.Returned["failedLabels"]);
        Assert.Equal("2 done, 1 failed: 7", mixed.Message!.Texts["en"]);
        Assert.Equal("2 انجام شد، 1 ناموفق: 7", mixed.Message.Texts["fa"]);

        calls.Clear();
        var unknown = await bulk.ExecuteAsync(Post("3", "explode"), default);
        Assert.False(unknown.Ok);
        Assert.Equal("Invalid action", unknown.FormError!.Texts["en"]);
        Assert.False((await bulk.ExecuteAsync(Post("", "assign"), default)).Ok);
        Assert.False((await bulk.ExecuteAsync(Post("1,2,3,4", "assign"), default)).Ok);   // more than max
        Assert.False((await bulk.ExecuteAsync(Post("1,x", "assign"), default)).Ok);
        Assert.Empty(calls);
        Assert.Null(RecordBulkAction.Ids("1,-2"));
        Assert.Equal([5, 6], RecordBulkAction.Ids(" 5 ,6, 5 ")!);
        Assert.Contains("/actions", bulk.ValidateParameters(Obj("""{ "ids": "ids", "choose": "action" }""")).Select(e => e.Pointer));
        Assert.Contains("/pass", bulk.ValidateParameters(Obj("""{ "ids": "ids", "choose": "action", "actions": { "a": "k" }, "pass": { "id": "x" } }""")).Select(e => e.Pointer));
    }

    // ---------- P21: notify targets ----------

    private const string Notify = """
        { "kind": "notify", "to": [ { "employee": "assigned-to" }, { "members": { "model": "wq.watcher", "match": { "task": "id" }, "employee": "employee", "where": { "muted": false } } }, { "roles": ["Lead"] } ],
          "exceptActor": true, "when": "values['assigned-to'] != row['assigned-to']", "title": { "fa": "کار {key}", "en": "Task {key}" }, "link": "/TaskManager/Details/{id}?k={key}" }
        """;

    [Fact]
    public void A_notify_effect_names_employees_members_and_roles()
    {
        var effect = Obj(Notify);
        Assert.True(RecordNotify.IsExtended(effect));
        Assert.False(RecordNotify.IsExtended(Obj("""{ "kind": "notify", "roles": ["Lead"], "text": { "fa": "ا", "en": "A" } }""")));   // the old effect keeps its path
        Assert.Empty(Pointers(e => RecordNotify.Check(effect, "/e", e)));
        var record = new Dictionary<string, object?> { ["assigned-to"] = 14, ["key"] = "OPS 7" };
        Assert.Equal([14], RecordNotify.Employees(effect, record));
        var watcher = ModelRecords.Parse("wq", "watcher", """
            { "fields": [ { "slug": "task", "type": "number", "title": { "fa": "کار", "en": "Task" } }, { "slug": "employee", "type": "number", "title": { "fa": "کارمند", "en": "Employee" } },
                          { "slug": "muted", "type": "bool", "title": { "fa": "بی‌صدا", "en": "Muted" } } ] }
            """);
        var (sql, parameters) = RecordNotify.MembersSql(watcher, (JsonObject)effect["to"]![1]!["members"]!, 31, record)!.Value;
        Assert.Equal("SELECT DISTINCT [employee] FROM [wq].[watcher] WHERE [task] = @p0 AND [muted] = @p1;", sql);
        Assert.Equal(new object?[] { 31, false }, parameters);
        // the targets are united once, the actor is left out, at most max
        Assert.Equal([5, 6], RecordNotify.Pick([(5, "ali"), (6, "reza"), (5, "ali"), (9, "Sara")], "sara", true, 10));
        Assert.Equal([5, 6, 9], RecordNotify.Pick([(5, "ali"), (6, "reza"), (9, "Sara")], "sara", false, 10));
        Assert.Equal([5], RecordNotify.Pick([(5, "ali"), (6, "reza")], null, true, 1));
        // when: over the row before and the values after
        Assert.True(RecordNotify.Holds(effect, new Dictionary<string, object?> { ["assigned-to"] = 3 }, record, DateTime.Now));
        Assert.False(RecordNotify.Holds(effect, new Dictionary<string, object?> { ["assigned-to"] = 14 }, record, DateTime.Now));
        Assert.True(RecordNotify.Holds(effect, null, record, DateTime.Now));   // a create has no row before
        Assert.Equal("Task OPS 7", RecordNotify.Fill("Task {key}", 31, record));
        Assert.Equal("/TaskManager/Details/31?k=OPS%207", RecordNotify.Fill("/TaskManager/Details/{id}?k={key}", 31, record, escape: true));
    }

    [Theory]
    [InlineData("""{ "kind": "notify", "to": [ { "group": "x" } ] }""", "/e/to/0")]
    [InlineData("""{ "kind": "notify", "to": [ { "members": { "model": "wq.watcher", "employee": "employee" } } ] }""", "/e/to/0")]
    [InlineData("""{ "kind": "notify", "to": [ { "roles": ["A"] } ], "when": "values.x ==" }""", "/e/when")]
    [InlineData("""{ "kind": "notify", "to": [ { "roles": ["A"] } ], "link": "https://elsewhere" }""", "/e/link")]
    [InlineData("""{ "kind": "notify", "to": [ { "roles": ["A"] } ], "exceptActor": "yes" }""", "/e/exceptActor")]
    public void A_wrong_notify_input_is_refused(string effect, string pointer)
        => Assert.Equal([pointer], Pointers(e => RecordNotify.Check(Obj(effect), "/e", e)));

    [Fact]
    public void A_record_action_takes_notify_effects_after_the_write()
    {
        var create = new RecordCreateAction(null!);
        Assert.Empty(create.ValidateParameters(Obj("""{ "recordType": "wq.link", "map": { "a": "kind" }, "after": [ """ + Notify + " ] }")));
        Assert.Equal(["/after/0/title"], create.ValidateParameters(Obj("""{ "recordType": "wq.link", "map": { "a": "kind" }, "after": [ { "kind": "notify", "to": [ { "roles": ["A"] } ] } ] }""")).Select(e => e.Pointer));
        Assert.Equal(["/after/0/kind"], create.ValidateParameters(Obj("""{ "recordType": "wq.link", "map": { "a": "kind" }, "after": [ { "kind": "set-field" } ] }""")).Select(e => e.Pointer));
        Assert.True(RecordEffects.Has(Obj("""{ "after": [ {} ] }""")));
        Assert.False(RecordEffects.Has(Obj("""{ "recordType": "wq.link" }""")));
    }

    // ---------- P24: one record as a JSON object ----------

    private const string Context = """
        { "recordType": "wq.article", "require": ["key"], "where": { "help-key": "param:key", "is-published": true }, "sort": [ { "first": { "article-type": "Page" } }, "display-order" ],
          "fields": { "code": "code", "title": "title" }, "add": { "url": "/Help/Article?code={code|url}", "languageCode": "$language" },
          "lists": { "related": { "linkedFrom": "related", "where": { "is-published": true }, "fields": { "code": "code", "title": "title" } } },
          "flags": { "hasVisual": { "recordType": "wq.visual", "parent": "article", "where": { "is-published": true } } }, "found": "found" }
        """;

    [Fact]
    public void A_record_object_checks_its_shape_and_builds_the_pick_and_the_texts()
    {
        var provider = new RecordObjectProvider();
        Assert.Equal("record-object", provider.Key);
        Assert.Empty(provider.ValidateParameters(Obj(Context)));
        Assert.Contains("/fields", provider.ValidateParameters(Obj("""{ "recordType": "wq.article", "where": { "code": "param:code" } }""")).Select(e => e.Pointer));
        Assert.Contains("/where", provider.ValidateParameters(Obj("""{ "recordType": "wq.article", "fields": { "code": "code" } }""")).Select(e => e.Pointer));
        Assert.Contains("/lists/related", provider.ValidateParameters(Obj("""{ "recordType": "wq.article", "where": { "code": "param:code" }, "fields": { "code": "code" }, "lists": { "related": { "fields": { "code": "code" } } } }""")).Select(e => e.Pointer));
        Assert.Contains("/fields", provider.ValidateParameters(Obj("""{ "recordType": "wq.article", "where": { "code": "param:code" }, "fields": { "found": "code" } }""")).Select(e => e.Pointer));   // a JSON name used twice

        var type = ModelRecords.Parse("wq", "article", """
            { "fields": [ { "slug": "code", "type": "text", "title": { "fa": "کد", "en": "Code" } }, { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
                          { "slug": "article-type", "type": "text", "title": { "fa": "نوع", "en": "Type" } }, { "slug": "display-order", "type": "number", "title": { "fa": "ترتیب", "en": "Order" } } ] }
            """);
        var parameters = new List<object?>();
        var order = RecordObjectProvider.OrderSql(type, Obj(Context)["sort"] as JsonArray, new RecordFilter(type, parameters), "en");
        Assert.Equal("CASE WHEN [article-type] = @p0 THEN 0 ELSE 1 END, [display-order] ASC, [id] ASC", order);
        Assert.Equal(new object?[] { "Page" }, parameters);
        Assert.Equal("[id] ASC", RecordObjectProvider.OrderSql(type, null, new RecordFilter(type, []), "en"));

        var row = new Dictionary<string, object?> { ["id"] = 4, ["code"] = "A B/1", ["title"] = "Pumps", ["display-order"] = 2 };
        Assert.Equal("/Help/Article?code=A%20B%2F1", RecordObjectProvider.Added("/Help/Article?code={code|url}", row, "fa"));
        Assert.Equal("A B/1 - Pumps", RecordObjectProvider.Added("{code} - {title}", row, "fa"));
        Assert.Equal("fa", RecordObjectProvider.Added("$language", row, "fa-IR"));
        // the names and the casing of the JSON are the definition's
        Assert.Equal("""{"code":"A B/1","title":"Pumps","order":2,"missing":null}""", RecordObjectProvider.Mapped(Obj("""{ "code": "code", "title": "title", "order": "display-order", "missing": "nothing" }"""), row).ToJsonString(
            new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public void A_refusal_text_of_a_rule_or_a_unique_rule_shows_the_value_of_a_field_of_the_saved_record()
    {
        // SCRUM-1250 (wave 2, Help): "The article code «{code}» is already in use."
        var text = PEMS.UI.Abstractions.TranslatableText.Of(("en", "The code «{code}» of {order-no} is in use; {nothing} stays."), ("fa", "کد «{code}» استفاده شده است."));
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = "A-1", ["order-no"] = 7, ["empty"] = null };
        var filled = RecordWrites.Fill(text, row);
        Assert.Equal("The code «A-1» of 7 is in use; {nothing} stays.", filled.Texts["en"]);
        Assert.Equal("کد «A-1» استفاده شده است.", filled.Texts["fa"]);
        Assert.Equal("It is «».", RecordWrites.Fill(PEMS.UI.Abstractions.TranslatableText.Of(("en", "It is «{empty}».")), row).Texts["en"]);
        // a text without a slot, and a save without a row, read as before
        var plain = PEMS.UI.Abstractions.TranslatableText.Of(("en", "This already exists."));
        Assert.Same(plain, RecordWrites.Fill(plain, row));
        Assert.Same(text, RecordWrites.Fill(text, null));
    }
}
