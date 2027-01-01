using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Grids;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1419: what the graphical editor does with a draft and what its sources show of it, over the real definition service. Synthetic definitions only.</summary>
public sealed class DefinitionStudioTests
{
    private const string User = "tester", Model = "core:model:shop.order", Flow = "core:flow:shop.order";

    private const string Order = """
        { "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" }, "maxLength": 20 }, { "slug": "amount", "type": "decimal", "title": { "en": "Amount", "fa": "مبلغ" } },
                      { "slug": "due", "type": "date", "title": { "en": "Due", "fa": "سررسید" } } ] }
        """;

    private const string Life = """
        { "flow": { "slug": "order-life", "model": "order" },
          "statuses": [ { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true }, { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [ { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "draft" ], "to": "done", "roles": [ "Buyer" ], "condition": "record.amount > 10",
                             "effects": [ { "kind": "set-field", "field": "code", "value": "'X'" } ] } ] }
        """;

    private static readonly string WithLife = Order.TrimEnd()[..^1] + """, "workflows": { "shop.order": { "title": { "en": "Life", "fa": "چرخه" }, "payload": """
        + Life.Replace(", \"model\": \"order\"", "") + " } } }";

    internal sealed record World(DefinitionService Definitions, DefinitionDesigner Designer, DefinitionWorkbench Workbench, IServiceScopeFactory Scopes)
    {
        public async Task<JsonObject> DraftAsync(string kind = "flow")
            => (JsonObject)JsonNode.Parse((await Definitions.GetDraftAsync((await Definitions.FindAsync("core", kind, "shop.order"))!.Id)).Value!.PayloadJson)!;

        public async Task<List<JsonObject>> RowsAsync(IGridDataProvider provider, Dictionary<string, string?> parameters, params (string Field, string Value)[] filters)
        {
            var grid = new GridRequest(1, 200, [], filters.Select(f => new GridFilter(f.Field, "eq", f.Value)).ToList(), null);
            return (await provider.QueryAsync(new GridDataRequest(grid, "en", ["SystemAdmin"], User, parameters), CancellationToken.None)).Items.Cast<JsonObject>().ToList();
        }
    }

    internal static async Task<World> NewAsync(params (string Kind, string Payload)[] definitions)
    {
        var db = new DefinitionTestWorld().NewContext();
        var steps = new DraftSteps(new MemoryCache(new MemoryCacheOptions()));
        var kinds = new IDefinitionPart[] { new ModelDefinitionKind(), new ScreenDefinitionKind(), new ModuleDefinitionKind(), new WorkflowDefinitionPart() };
        var service = new DefinitionService(db, kinds, new DefinitionLimits(), new DefinitionStore(db, new MemoryCache(new MemoryCacheOptions())), null, [steps]);
        foreach (var (kind, payload) in definitions)
            Assert.True((await service.CreateAsync(new CreateDefinition(kind, kind == "module" ? "shop" : "shop.order", "core", """{"en":"Order","fa":"سفارش"}""", null, payload, "first"), User)).Success);
        var services = new ServiceCollection().AddSingleton<IDefinitionService>(service);
        foreach (var kind in kinds) services.AddSingleton(kind);
        var designer = new DefinitionDesigner(service, new Counted(service), steps: steps);
        services.AddSingleton<IDefinitionDesigner>(designer).AddSingleton<IDefinitionAccess>(new Everybody());
        return new(service, designer, new DefinitionWorkbench(service, new DefinitionImpactService(db, [])),
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
    }

    private sealed class Everybody : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private static void Done((bool Success, string? Error) result) => Assert.True(result.Success, result.Error);

    [Fact]
    public async Task Everything_a_definition_can_say_has_a_card_also_what_it_does_not_say_yet()
    {
        var world = await NewAsync(("model", Order), ("flow", Life));
        async Task<JsonArray> CardsAsync(string show, string at, string tab = "") => (JsonArray)Assert.Single(await world.RowsAsync(new DefinitionSectionsProvider(world.Scopes),
            new() { ["openUrl"] = "/p/x?at={at}" }, ("ref", Stored), ("show", show), ("at", at), ("tab", tab)))["items"]!;
        Assert.Contains(await CardsAsync("tab", "", "workflow"), c => (string?)c!["url"] == "/p/x?at=%2Freminders");
        Assert.Empty(await CardsAsync("held", "/reminders"));
        Assert.EndsWith("&add=yes", (string)Assert.Single(await CardsAsync("more", "/reminders"))!["url"]!, StringComparison.Ordinal);
        Assert.NotEmpty(await CardsAsync("held", "/fields/0"));
    }

    [Fact]
    public async Task The_next_status_comes_with_the_step_that_leads_to_it()
    {
        var world = await NewAsync(("model", Order), ("flow", Life));
        Done(await world.Designer.SaveNextStatusAsync(Flow, new NextStatusInput(After: "done", TitleEn: "Archived", TitleFa: "بایگانی", Final: "true", Tone: "secondary", StepEn: "Archive", StepFa: "بایگانی کردن", Roles: "Buyer"), User));
        var flow = await world.DraftAsync();
        Assert.Equal(["draft", "done", "archived"], Slug.SlugsIn(flow["statuses"]));
        Assert.Equal(("secondary", true), ((string?)flow["statuses"]![2]!["tone"], (bool)flow["statuses"]![2]!["final"]!));
        Assert.Null(flow["statuses"]![1]!["final"]);                                              // something follows it now
        Assert.Equal(("archive", "done", "archived", "Buyer"), ((string?)flow["transitions"]![1]!["slug"], (string?)flow["transitions"]![1]!["from"]![0], (string?)flow["transitions"]![1]!["to"], (string?)flow["transitions"]![1]!["roles"]![0]));
        Assert.False((await world.Designer.SaveNextStatusAsync(Flow, new NextStatusInput(After: "done", TitleEn: "Next", TitleFa: "", StepEn: "Go", StepFa: "برو"), User)).Success);
        Assert.False((await world.Designer.SaveNextStatusAsync(Flow, new NextStatusInput(After: "gone", TitleEn: "Next", TitleFa: "بعدی", StepEn: "Go", StepFa: "برو"), User)).Success);
    }

    [Fact]
    public async Task A_new_status_goes_with_its_steps_and_a_published_one_is_only_retired()
    {
        var world = await NewAsync(("model", Order), ("flow", Life));
        Done(await world.Designer.RemoveItemAsync(Flow, "statuses", "done", User));
        var flow = await world.DraftAsync();
        Assert.Equal(["draft"], Slug.SlugsIn(flow["statuses"]));
        Assert.Empty((JsonArray)flow["transitions"]!);

        world = await NewAsync(("model", Order));
        Assert.True((await world.Workbench.PublishAsync(Model, User)).Success);
        Done(await world.Designer.RemoveItemAsync(Model, "fields", "amount", User));
        Assert.True((bool)(await world.DraftAsync("model"))["fields"]![1]!["retired"]!);
        Done(await world.Designer.RemoveItemAsync(Model, "fields", "amount", User));               // the same button brings it back
        Assert.Null((await world.DraftAsync("model"))["fields"]![1]!["retired"]);
    }

    [Fact]
    public async Task A_card_is_put_at_its_place_and_the_last_step_is_taken_back()
    {
        var world = await NewAsync(("model", Order));
        Done(await world.Designer.MoveToAsync(Model + "|/fields|0", 2, User));
        Assert.Equal(["amount", "due", "code"], Slug.SlugsIn((await world.DraftAsync("model"))["fields"]));
        Done(await world.Designer.MoveToAsync(Model + "|/fields|2", 0, User));
        Done(await world.Designer.UndoDraftAsync(Model, User));
        Assert.Equal(["amount", "due", "code"], Slug.SlugsIn((await world.DraftAsync("model"))["fields"]));
        Done(await world.Designer.UndoDraftAsync(Model, User));
        Assert.Equal(["code", "amount", "due"], Slug.SlugsIn((await world.DraftAsync("model"))["fields"]));
        Assert.False((await world.Designer.UndoDraftAsync(Model, User)).Success);                    // the draft as it was made
        Assert.False((await world.Designer.MoveToAsync(Model + "|/fields|9", 0, User)).Success);
        Assert.False((await world.Designer.MoveToAsync("nonsense", 0, User)).Success);
    }

    [Fact]
    public async Task A_name_and_an_order_of_statuses_are_undone_in_the_order_they_were_made()
    {
        var world = await NewAsync(("model", WithLife));
        Assert.True((await world.Workbench.PublishAsync(Model, User)).Success);
        var cards = await world.RowsAsync(new DefinitionCardsProvider(world.Scopes), [], ("ref", Model), ("list", "statuses"));
        Assert.Equal(["Draft", "Done"], cards.Select(c => (string)c["title"]!));
        Done(await world.Designer.MoveToAsync((string)cards[1]["key"]!, 0, User));
        Done(await world.Designer.SaveNameAsync(Model, "Purchase", "خرید", User));
        async Task<(string? First, string Name)> NowAsync() => ((string?)(await world.RowsAsync(new DefinitionCardsProvider(world.Scopes), [], ("ref", Model), ("list", "statuses")))[0]["title"],
            Assert.Single(await world.Designer.NameAsync(Model)).TitleEn);
        Assert.Equal(("Done", "Purchase"), await NowAsync());
        Done(await world.Designer.UndoDraftAsync(Model, User));
        Assert.Equal(("Done", "Order"), await NowAsync());
        Done(await world.Designer.UndoDraftAsync(Model, User));
        Assert.Equal(("Draft", "Order"), await NowAsync());
    }

    [Fact]
    public async Task The_publish_form_tells_the_changes_of_the_draft()
    {
        var world = await NewAsync(("model", Order));
        Assert.True((await world.Workbench.PublishAsync(Model, User)).Success);
        Assert.Equal(0, Assert.Single(await world.Designer.PublishSummaryAsync(Model, "en")).Count);
        Done(await world.Designer.RemoveItemAsync(Model, "fields", "amount", User));
        var summary = Assert.Single(await world.Designer.PublishSummaryAsync(Model, "en"));
        Assert.Equal(("shop", "order", 1, "Field \"Amount\" changed: in use or not."), (summary.Module, summary.Model, summary.Count, summary.Changes));
    }

    [Fact]
    public async Task A_model_is_published_undone_and_told_together_with_its_workflow()
    {
        var world = await NewAsync(("module", """{ "module": { "slug": "shop" } }"""), ("model", WithLife));
        var published = await world.Workbench.PublishAsync(Model, User);
        Assert.True(published.Success, published.Message);
        Assert.Equal([Flow], (await world.Designer.FlowsAsync(Model, "en")).Select(f => f.Value));
        Assert.False(Assert.Single(await world.Designer.TreeAsync("shop"), r => r.Key == "shop.order").Draft);

        Done(await world.Designer.RemoveItemAsync(Model, "fields", "amount", User));
        Done(await world.Designer.SaveWorkflowStatusAsync(Flow, new WorkflowStatusInput("done", "done", "Finished", "تمام", Final: "true"), User));
        Assert.Equal((2, "shop.order"), (await world.Designer.PublishSummaryAsync(Model, "en")) is [var both] ? (both.Count, both.Key) : default);
        Assert.Contains("Workflow \"Life\": Status \"Finished\" changed: name.", (await world.Designer.PublishSummaryAsync(Model, "en"))[0].Changes);
        var marks = (JsonArray)Assert.Single(await world.RowsAsync(new DefinitionStateProvider(world.Scopes), [], ("ref", Model)))["marks"]!;
        Assert.Contains(marks, m => ((string)m!["label"]!).Contains('2'));
        Assert.True(Assert.Single(await world.Designer.TreeAsync("shop"), r => r.Key == "shop.order").Draft);

        Done(await world.Designer.UndoDraftAsync(Model, User));                    // the last save was in the workflow
        Assert.Equal((1, "Field \"Amount\" changed: in use or not."), (await world.Designer.PublishSummaryAsync(Model, "en")) is [var one] ? (one.Count, one.Changes) : default);
        Done(await world.Designer.UndoDraftAsync(Model, User));
        Assert.Equal(0, Assert.Single(await world.Designer.PublishSummaryAsync(Model, "en")).Count);
        Assert.False((await world.Designer.UndoDraftAsync(Model, User)).Success);
    }

    [Fact]
    public async Task A_second_workflow_is_found_before_it_is_published_and_only_the_published_one_has_fixed_basics()
    {
        var world = await NewAsync(("module", """{ "module": { "slug": "shop" } }"""), ("model", WithLife));
        Assert.True((await world.Workbench.PublishAsync(Model, User)).Success);
        const string second = "core:flow:shop.order-approval", places = "/workflows/shop.order-approval";
        // added in the form of the section: a name and a title are enough
        var added = await world.Designer.SavePartAsync(Stored, "/workflows", """{ "part-shape": "entry", "part-name": "Order approval", "part-en-title": "Approval", "part-fa-title": "تأیید" }""", User);
        Assert.True(added.Success, added.Error);
        // a name the key cannot be made from is refused at once, not at publishing
        foreach (var name in new[] { "تأیید", "other.approval", "shop." })
            Assert.False((await world.Designer.SavePartAsync(Stored, "/workflows", $$"""{ "part-shape": "entry", "part-name": "{{name}}", "part-fa-title": "تأیید" }""", User)).Success, name);
        Assert.Equal([(Flow, true), (second, false)], (await world.Designer.FlowsAsync(Model, "en")).Select(f => (f.Value, f.Open)));
        Assert.Equal([(Flow, false), (second, true)], (await world.Designer.FlowsAsync(Model, "en", second)).Select(f => (f.Value, f.Open)));
        Done(await world.Designer.SaveWorkflowStatusAsync(second, new WorkflowStatusInput("", "", "Waiting", "منتظر"), User));
        async Task<IEnumerable<string>> StatusesAsync(string reference, string? pointer = null)
            => (await world.Designer.SlugOptionsAsync(reference, "statuses", "en", pointer)).Select(s => s.Value);
        Assert.Equal(["waiting"], await StatusesAsync(second));
        Assert.Equal(["waiting"], await StatusesAsync(Stored, places + "/payload/transitions"));
        Assert.Equal(["draft", "done"], await StatusesAsync(Model));
        Assert.Equal(Model, await FlowsOfModel.ModelOfAsync(world.Definitions, second));

        var served = (await ServedDefinitions.FindAsync(world.Definitions, Stored))!;
        var fixedPlaces = ReadOnlyPlaces.Of(served, await ServedDefinitions.CurrentAsync(world.Definitions, served));
        Assert.NotNull(fixedPlaces.At("/workflows/shop.order/payload/flow/of"));   // also what it does not say
        Assert.Null(fixedPlaces.At(places + "/payload/flow/model"));
    }

    [Fact]
    public async Task The_last_item_takes_its_list_along()
    {
        var world = await NewAsync(("model", Order.TrimEnd()[..^1] + """, "rules": { "unique": [ { "fields": [ "code" ] }, { "fields": [ "due" ] } ] } }"""));
        Done(await world.Designer.RemoveRowAsync(Stored + "|/rules/unique|0", User));
        Assert.Single((JsonArray)(await world.DraftAsync("model"))["rules"]!["unique"]!);
        Done(await world.Designer.RemoveRowAsync(Stored + "|/rules/unique|0", User));
        Assert.Null((await world.DraftAsync("model"))["rules"]!["unique"]);
    }

    private const string Shown = """
        { "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } }, { "slug": "amount", "type": "decimal", "title": { "en": "Amount", "fa": "مبلغ" } },
                      { "slug": "supplier", "type": "lookup", "target": "shop.supplier", "title": { "en": "Supplier", "fa": "تأمین‌کننده" } } ],
          "list": { "orders": { "rows": { "fields": [ "code" ] }, "columns": [ "code", { "key": "supplierIdName", "width": 200 }, { "key": "_actions", "type": "actions" } ] } },
          "form": { "order": { "fields": [ "code", { "name": "supplierId", "label": { "en": "Bought from", "fa": "خرید از" }, "span": 2 } ], "save": { "map": [ "code" ] } },
                      "order-both": { "fields": [ "code" ], "create": { "save": { "handler": "record.create", "map": { "code": "code" } } }, "edit": { "save": { "handler": "record.update", "map": { "code": "code" } } } },
                      "order-raise": { "fields": [ "code" ], "actionKey": "order-raise" },
                      "order-note": { "fields": [ "code" ], "save": { "steps": [ { "handler": "record.create", "parameters": { "model": "shop.order-note", "map": { "code": "code" } } } ] } },
                      "order-steps": { "fields": [ { "field": "code" } ], "save": { "steps": [ { "handler": "record.create", "writes": [ "code" ] }, { "handler": "record.create", "parameters": { "model": "shop.order-note", "map": { "note": "code" } } } ] } },
                      "order-first": { "fields": [ "code" ], "save": { "steps": [ { "handler": "record.create", "parameters": { "map": { "code": "code" } } }, { "handler": "record.create", "parameters": { "model": "shop.order-note", "map": { "note": "code" } } } ] } },
                      "order-asked": { "fields": [ "code" ], "save": { "steps": [ { "handler": "record.create" } ] } },
                      "order-flat": { "fields": [ "code" ], "save": { "steps": [ { "handler": "record.update", "map": [ "code" ] } ] } } } }
        """;

    private const string Stored = Model + "@stored";

    [Fact]
    public async Task A_text_shown_in_a_list_is_found_by_its_search_box_and_a_number_is_not()
    {
        var world = await NewAsync(("model", """
            { "fields": [ { "slug": "code", "type": "text" }, { "slug": "colour", "type": "text", "title": { "en": "Colour", "fa": "رنگ" } }, { "slug": "amount", "type": "decimal" } ],
              "list": { "orders": { "rows": { "fields": [ "code" ], "search": [ "code" ] }, "columns": [ "code" ] } } }
            """));
        foreach (var field in new[] { "colour", "amount" }) Done(await world.Designer.AddLineAsync(Stored, "/list/orders/columns", field, null, User));
        Assert.Equal(["code", "colour"], ((JsonArray)(await world.DraftAsync("model"))["list"]!["orders"]!["rows"]!["search"]!).Select(f => (string)f!));
    }

    [Fact]
    public async Task A_field_is_shown_in_the_list_and_the_form_with_what_they_read_and_save()
    {
        var world = await NewAsync(("model", Shown));
        Done(await world.Designer.AddLineAsync(Stored, "/list/orders/columns", "amount", null, User));
        Done(await world.Designer.AddLineAsync(Stored, "/form/order/fields", "amount", null, User));
        var model = await world.DraftAsync("model");
        Assert.Equal("amount", (string?)model["list"]!["orders"]!["columns"]![2]);                       // before the buttons
        Assert.Equal(["code", "amount"], ((JsonArray)model["list"]!["orders"]!["rows"]!["fields"]!).Select(f => (string)f!));
        Assert.Equal("amount", (string?)model["form"]!["order"]!["save"]!["map"]!["amount"]);
        Done(await world.Designer.AddLineAsync(Stored, "/form/order-both/fields", "amount", null, User));
        var both = (await world.DraftAsync("model"))["form"]!["order-both"]!;
        Assert.All(["create", "edit"], mode => Assert.Equal("amount", (string?)both[mode]!["save"]!["map"]!["amount"]));   // a new record and one that is there
        Done(await world.Designer.AddLineAsync(Stored, "/form/order-steps/fields", "amount", null, User));   // SCRUM-1429: the step that writes the model itself gets the field, the step of another model stays
        var steps = (await world.DraftAsync("model"))["form"]!["order-steps"]!;
        Assert.Equal("amount", (string?)steps["fields"]![1]!["field"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"handler":"record.create","writes":["code","amount"]},{"handler":"record.create","parameters":{"model":"shop.order-note","map":{"note":"code"}}}]"""), steps["save"]!["steps"]), steps.ToJsonString());
        Done(await world.Designer.RemoveLineAsync(Stored + "|/form/order-steps/fields|1", User));
        Assert.Equal("""["code"]""", (await world.DraftAsync("model"))["form"]!["order-steps"]!["save"]!["steps"]![0]!["writes"]!.ToJsonString());
        Done(await world.Designer.AddLineAsync(Stored, "/form/order-first/fields", "amount", null, User));   // SCRUM-1430: of two records it makes, the one of the model gets the field
        Assert.Equal([["amount", "code"], ["note"]], ((JsonArray)(await world.DraftAsync("model"))["form"]!["order-first"]!["save"]!["steps"]!).Select(s => ((JsonObject)s!["parameters"]!["map"]!).Select(f => f.Key).Order().ToArray()));
        Done(await world.Designer.AddLineAsync(Stored, "/form/order-asked/fields", "amount", null, User));   // it saves what the form asks: nothing else to change
        Done(await world.Designer.AddLineAsync(Stored, "/form/order-flat/fields", "amount", null, User));
        var forms = (await world.DraftAsync("model"))["form"]!;
        Assert.Equal("""[{"handler":"record.create"}]""", forms["order-asked"]!["save"]!["steps"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"code":"code","amount":"amount"}"""), forms["order-flat"]!["save"]!["steps"]![0]!["map"]));
        Assert.False((await world.Designer.AddLineAsync(Stored, "/form/order-raise/fields", "amount", null, User)).Success);   // an action of its own
        Assert.False((await world.Designer.AddLineAsync(Stored, "/form/order-note/fields", "amount", null, User)).Success);    // it writes a record of another model
        Assert.False((await world.Designer.AddLineAsync(Stored, "/form/order/fields", "amount", null, User)).Success);      // twice
        Assert.False((await world.Designer.AddLineAsync(Stored, "/form/order/fields", "nothing", null, User)).Success);

        Done(await world.Designer.RemoveLineAsync(Stored + "|/form/order/fields|2", User));
        model = await world.DraftAsync("model");
        Assert.False(((JsonObject)model["form"]!["order"]!["save"]!["map"]!).ContainsKey("amount"));                 // not saved as empty
        Assert.Contains("amount", Slug.SlugsIn(model["fields"]));
    }

    [Fact]
    public async Task A_form_with_several_steps_asks_which_one_saves_a_new_field()
    {
        var world = await NewAsync(("model", """
            { "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } }, { "slug": "reason", "type": "text", "title": { "en": "Reason", "fa": "علت" } } ],
              "form": { "split": { "fields": [ "code" ], "save": { "steps": [ { "handler": "record.update", "map": { "code": "code" } },
                                   { "handler": "record.update", "id": "step:next.id", "when": "steps.next.found == 'true'", "map": { "code": "code" } },
                                   { "handler": "record.create", "model": "shop.order-note", "map": { "code": "text" } } ] } },
                        "refuse": { "fields": [ "code" ], "step": "refuse" } } }
            """));
        const string lines = "/form/split/fields";
        Task<List<JsonObject>> RestAsync(string form) => world.RowsAsync(new DefinitionLinesProvider(world.Scopes),
            new() { ["url"] = "/f/ask?lines={lines}&field={field}", ["buttons"] = """[{ "action": "add" }]""" }, ("ref", Stored), ("section", "form"), ("view", form), ("show", "rest"));
        var card = Assert.Single(await RestAsync("split"));
        Assert.Equal(("/f/ask?lines=%2Fform%2Fsplit%2Ffields&field=reason", 0), ((string)card["url"]!, card["buttons"]!.AsArray().Count));   // the card opens the question
        Assert.Equal(["1", "2", FormSaves.Everywhere], (await world.Designer.SaveStepsAsync(Stored, lines, "en")).Select(s => s.Value));
        Assert.False((await world.Designer.AddLineAsync(Stored, lines, "reason", null, User)).Success);
        Assert.False((await world.Designer.AddLineAsync(Stored, lines, "reason", "3", User)).Success);        // the record of another model

        Done(await world.Designer.AddLineAsync(Stored, lines, "reason", "1", User));
        var steps = (await world.DraftAsync("model"))["form"]!["split"]!["save"]!["steps"]!.AsArray();
        Assert.Equal([true, false, false], steps.Select(s => ((JsonObject)s!["map"]!).ContainsKey("reason")));
        Done(await world.Designer.RemoveLineAsync(Stored + "|" + lines + "|1", User));
        Done(await world.Designer.AddLineAsync(Stored, lines, "reason", FormSaves.Everywhere, User));
        steps = (await world.DraftAsync("model"))["form"]!["split"]!["save"]!["steps"]!.AsArray();
        Assert.Equal([true, true, false], steps.Select(s => ((JsonObject)s!["map"]!).ContainsKey("reason")));

        Assert.Equal("add", (string?)Assert.Single(await RestAsync("refuse"))["buttons"]![0]!["action"]);
        Assert.Contains("workflow", (await world.Designer.AddLineAsync(Stored, "/form/refuse/fields", "reason", null, User)).Error, StringComparison.Ordinal);   // it says why
    }

    [Fact]
    public async Task The_columns_of_a_table_inside_a_page_are_changed_like_those_of_a_list()
    {
        var world = await NewAsync(("model", """
            { "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } }, { "slug": "amount", "type": "decimal", "title": { "en": "Amount", "fa": "مبلغ" } } ],
              "sources": { "same-day": { "title": { "en": "Of the same day", "fa": "همان روز" }, "fields": [ "code" ] } },
              "detail": { "order": { "title": { "en": "Order", "fa": "سفارش" }, "parts": { "content": [
                { "id": "near", "table": "/d/same-day?f.id={{params.id}}", "columns": [ "code", { "width": 80, "actions": [] } ] },
                { "id": "notes", "table": "/d/order-notes", "columns": [ "text", "author" ] } ] } } } }
            """));
        const string near = "/detail/order/parts/content/0/columns", notes = "/detail/order/parts/content/1/columns";
        Task<List<JsonObject>> CardsAsync(string table, string show) => world.RowsAsync(new DefinitionLinesProvider(world.Scopes), [], ("ref", Stored), ("section", "list"), ("view", table), ("show", show));
        Assert.Equal([(near, "Order: Of the same day"), (notes, "Order: notes")], (await CardsAsync("", "views")).Select(v => ((string)v["key"]!, (string)v["title"]!)));
        Assert.Equal("Amount", (string?)Assert.Single(await CardsAsync(near, "rest"))["title"]);

        Done(await world.Designer.AddLineAsync(Stored, near, "amount", null, User));
        Done(await world.Designer.SaveLineAsync(Stored + "|" + near + "|0", "Number", "شماره", null, null, User));
        Done(await world.Designer.MoveToAsync(Stored + "|" + notes + "|1", 0, User));
        Assert.False((await world.Designer.AddLineAsync(Stored, notes, "amount", null, User)).Success);         // its rows are not of this model
        var model = await world.DraftAsync("model");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"field":"code","header":{"en":"Number","fa":"شماره"}},"amount",{"width":80,"actions":[]}]"""), JsonPointer.Resolve(model, near)));
        Assert.Equal(["code", "amount"], model["sources"]!["same-day"]!["fields"]!.AsArray().Select(f => (string)f!));
        Assert.Equal(["author", "text"], JsonPointer.Resolve(model, notes)!.AsArray().Select(f => (string)f!));
        Assert.Equal(("list", near), (await world.Designer.LineAsync(Stored + "|" + near + "|0")) is [var line] ? (line.Part, line.View) : default);
    }

    [Fact]
    public async Task A_line_keeps_only_what_differs_from_its_field()
    {
        var world = await NewAsync(("model", Shown));
        const string row = Stored + "|/list/orders/columns|0";
        Done(await world.Designer.SaveLineAsync(row, "Number", "شماره", 120, null, User));
        Assert.Equal(("list", "orders", "code", "Number", "120"), (await world.Designer.LineAsync(row)) is [var line] ? (line.Part, line.View, line.Name, line.TitleEn, line.Width) : default);
        Assert.False((await world.Designer.SaveLineAsync(row, "Number", "شماره", 120, null, User, "another")).Success);   // it was moved since
        Done(await world.Designer.SaveLineAsync(row, "", "", null, null, User, "code"));
        Assert.Equal("code", (string?)(await world.DraftAsync("model"))["list"]!["orders"]!["columns"]![0]);
        Assert.False((await world.Designer.SaveLineAsync(row, "Only English", "", null, null, User)).Success);
        Assert.False((await world.Designer.SaveLineAsync(row, null, null, 5000, null, User)).Success);
    }

    [Fact]
    public async Task A_published_field_gets_another_type_with_a_word_about_its_values()
    {
        var world = await NewAsync(("model", Order));
        Assert.Empty(await world.Designer.TypeChangeAsync(Model, "amount", "text"));                 // not published: the field form changes it
        Assert.False((await world.Designer.CheckTypeChangeAsync(Model, "amount", "text")).Success);
        Assert.True((await world.Workbench.PublishAsync(Model, User)).Success);
        Assert.Equal(("decimal", "text", 3, "many"), (await world.Designer.TypeChangeAsync(Model, "amount", "text")) is [var row] ? (row.From, row.To, row.Rows, row.Samples) : default);
        Done(await world.Designer.CheckTypeChangeAsync(Model, "amount", "text"));

        Assert.False((await world.Designer.SaveTypeChangeAsync(Model, "amount", "text", "", User)).Success);      // nobody said what becomes of the values
        Assert.False((await world.Designer.SaveTypeChangeAsync(Model, "amount", "lookup", "empty", User)).Success);   // no model to point to
        Done(await world.Designer.SaveTypeChangeAsync(Model, "amount", "text", "convert", User));
        var draft = await world.DraftAsync("model");
        Assert.Contains("\"from\":\"decimal\",\"values\":\"convert\"", draft.ToJsonString(), StringComparison.Ordinal);
        Done(await world.Designer.SaveTypeChangeAsync(Model, "amount", "decimal", "convert", User));   // the published type again: nothing is left of the change
        Assert.DoesNotContain("\"changed\"", (await world.DraftAsync("model")).ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>The counts of the engine (FieldChangeSqlTests has the real ones): three rows of a published field, one value that does not fit.</summary>
    private sealed class Counted(IDefinitionService definitions) : IFieldTypeChanges
    {
        public async Task<List<FieldTypeChange>> TypeChangeAsync(string reference, string field, string type, string? maxLength, string? precision, string? scale, string? target)
            => await ServedDefinitions.FindAsync(definitions, reference) is { } served && await ServedDefinitions.PublishedAsync(definitions, served.Row) is not null
                ? [new("decimal", type, 3, 2, 1, ["many"], false, [], null)] : [];
    }

    [Fact]
    public async Task A_step_is_saved_with_its_condition_as_rows_and_a_status_with_its_colour()
    {
        var world = await NewAsync(("model", Order), ("flow", Life));
        var values = Assert.IsType<TransitionItemValues>(Assert.Single(await world.Designer.SlugItemAsync(Flow, "transitions", "finish", culture: "en")));
        Assert.Equal(("amount | more | 10", "all", "", "Sets \"Code\" to X."), (values.ConditionRows, values.ConditionMatch, values.ConditionText, values.Effects));

        Done(await world.Designer.SaveWorkflowTransitionAsync(Flow, new WorkflowTransitionInput("finish", "finish", "Finish", "پایان", From: "draft", To: "done", Roles: "Buyer", ConditionMatch: "any", ConditionRows: "amount | more | 5\ncode | is | A"), User));
        Assert.Equal("record.amount > 5 || record.code == 'A'", (string?)(await world.DraftAsync())["transitions"]![0]!["condition"]);
        Assert.NotNull((await world.DraftAsync())["transitions"]![0]!["effects"]);                 // the form does not touch them
        Assert.False((await world.Designer.SaveWorkflowTransitionAsync(Flow, new WorkflowTransitionInput("finish", "finish", "Finish", "پایان", From: "draft", To: "done", Roles: "Buyer", ConditionMatch: "all", ConditionRows: "amount | more | much"), User)).Success);

        Done(await world.Designer.SaveWorkflowStatusAsync(Flow, new WorkflowStatusInput("done", "done", "Done", "انجام‌شده", Final: "true", Tone: "danger"), User));
        Assert.Equal("danger", (string?)(await world.DraftAsync())["statuses"]![1]!["tone"]);
        Done(await world.Designer.SaveWorkflowStatusAsync(Flow, new WorkflowStatusInput("done", "done", "Done", "انجام‌شده", Final: "true", Tone: "auto"), User));
        Assert.Null((await world.DraftAsync())["statuses"]![1]!["tone"]);
        Assert.Contains(new WorkflowDefinitionPart().Validate(DefinitionSections.HeadOf("flow", "shop.order", Life.Replace("\"final\": true", "\"final\": true, \"tone\": \"pink\""))!, new DefinitionLimits()), e => e.Pointer == "/statuses/1/tone");
    }

    [Fact]
    public async Task The_choices_of_a_field_are_saved_with_it_and_a_published_one_is_retired()
    {
        var world = await NewAsync(("model", Order));
        Task<(bool Success, string? Error)> Save(string? self, string choices)
            => world.Designer.SaveModelFieldAsync(Model, new ModelFieldInput(self, self, "Priority", "اولویت", Type: "choice", Choices: choices), User);
        Done(await Save(null, "Low | کم | \nHigh | زیاد | "));
        Assert.True((await world.Workbench.PublishAsync(Model, User)).Success);
        Done(await Save("priority", "Highest | بیشترین | high\nUrgent | فوری | "));
        var choices = (JsonArray)(await world.DraftAsync("model"))["fields"]![3]!["choices"]!;
        Assert.Equal(["high", "urgent", "low"], Slug.SlugsIn(choices));
        Assert.True((bool)choices[2]!["retired"]!);
        Assert.False((await Save("priority", "Low | ")).Success);
    }

    [Fact]
    public async Task The_picture_of_a_flow_has_its_addresses_and_an_absent_flow_the_way_to_make_it()
    {
        var world = await NewAsync(("model", Order), ("flow", Life));
        var parameters = new Dictionary<string, string?> { ["boxUrl"] = "/f/box?ref={ref}&slug={slug}", ["stepUrl"] = "/f/step?slug={slug}", ["addUrl"] = "/f/next?after={slug}", ["joinUrl"] = "/f/step?from={from}&to={to}", ["missingUrl"] = "/f/make?ref=core:model:{module}.{model}" };
        var provider = new FlowDiagramProvider(world.Scopes);
        Assert.Empty(provider.ValidateParameters((JsonObject)JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(parameters))!));
        Assert.NotEmpty(provider.ValidateParameters(new JsonObject { ["nothing"] = "x" }));

        var flow = Assert.Single(await world.RowsAsync(provider, parameters, ("ref", Flow)));
        Assert.Equal("/f/box?ref=core%3Aflow%3Ashop.order&slug=draft", (string?)flow["boxes"]![0]!["url"]);
        Assert.Equal(("primary", true, "success"), ((string?)flow["boxes"]![0]!["tone"], (bool)flow["boxes"]![0]!["first"]!, (string?)flow["boxes"]![1]!["tone"]));
        Assert.Equal("/f/step?from={from}&to={to}", (string?)flow["joinUrl"]);
        Assert.Equal("Buyer, with its condition, effects after it: 1", (string?)flow["steps"]![0]!["note"]);

        var missing = Assert.Single(await world.RowsAsync(provider, parameters, ("ref", "core:flow:shop.other")));
        Assert.Equal("/f/make?ref=core:model:shop.other", (string?)missing["start"]!["url"]);
    }

    [Fact]
    public async Task Fields_are_cards_with_their_type_in_words_and_what_the_draft_changes()
    {
        var world = await NewAsync(("model", Order));
        Assert.True((await world.Workbench.PublishAsync(Model, User)).Success);
        Done(await world.Designer.SaveModelFieldAsync(Model, new ModelFieldInput("amount", "amount", "Total", "جمع", Type: "decimal", Required: "true"), User));
        var parameters = new Dictionary<string, string?> { ["url"] = "/f/field?slug={slug}", ["types"] = """{ "decimal": { "icon": "bi-calculator", "title": { "en": "Decimal number", "fa": "عدد اعشاری" } } }""" };
        var cards = await world.RowsAsync(new DefinitionCardsProvider(world.Scopes), parameters, ("ref", Model), ("list", "fields"));
        Assert.Equal((Model + "|/fields|1", "Total", "Decimal number", "bi-calculator", "/f/field?slug=amount"),
            ((string?)cards[1]["key"], (string?)cards[1]["title"], (string?)cards[1]["subtitle"], (string?)cards[1]["icon"], (string?)cards[1]["url"]));
        Assert.Equal(["Must be filled", "Changed here"], ((JsonArray)cards[1]["marks"]!).Select(m => (string)m!["label"]!));
        Assert.Empty((JsonArray)cards[0]["marks"]!);
    }

    [Fact]
    public async Task An_older_model_is_shown_and_not_offered_for_change()
    {
        var world = await NewAsync(("model", """{ "fields": [ { "name": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } }, { "name": "note", "type": "text", "title": { "en": "Note", "fa": "یادداشت" } } ] }"""));
        var cards = await world.RowsAsync(new DefinitionCardsProvider(world.Scopes), new() { ["url"] = "/f/field?slug={slug}" }, ("ref", Model), ("list", "fields"));
        Assert.Equal(["Code", "Note"], cards.Select(c => (string)c["title"]!));
        Assert.All(cards, c => Assert.Null(c["url"]));
        var state = Assert.Single(await world.RowsAsync(new DefinitionStateProvider(world.Scopes), new() { ["olderUrl"] = "/p/general?ref={ref}" }, ("ref", Model)));
        Assert.Equal("/p/general?ref=core%3Amodel%3Ashop.order", (string?)state["notice"]!["url"]);
        var refused = await world.Designer.SaveModelFieldAsync(Model, new ModelFieldInput(null, null, "New", "تازه", Type: "text"), User);
        Assert.Contains("general editor", refused.Error);
    }

    [Fact]
    public async Task The_columns_of_a_list_carry_the_names_the_users_see_and_the_rest_waits_beside_them()
    {
        var world = await NewAsync(("model", Shown));
        var provider = new DefinitionLinesProvider(world.Scopes);
        var parameters = new Dictionary<string, string?> { ["url"] = "/f/line?row={row}", ["buttons"] = """[{ "label": { "en": "Show it", "fa": "نشان بده" }, "action": "add-line", "values": { "field": "{field}", "pointer": "{lines}" } }]""" };
        var columns = await world.RowsAsync(provider, parameters, ("ref", Stored), ("section", "list"), ("show", "lines"));
        Assert.Equal(["Code", "Supplier", "Row buttons"], columns.Select(c => (string)c["title"]!));   // supplierIdName shows the field supplier
        Assert.Null(columns[2]["url"]);
        var rest = Assert.Single(await world.RowsAsync(provider, parameters, ("ref", Stored), ("section", "list"), ("show", "rest")));
        Assert.Equal(("amount", "/list/orders/columns"), ((string?)rest["buttons"]![0]!["values"]!["field"], (string?)rest["buttons"]![0]!["values"]!["pointer"]));
        var form = await world.RowsAsync(provider, parameters, ("ref", Stored), ("section", "form"), ("show", "lines"));
        Assert.Equal(["Code", "Bought from"], form.Select(c => (string)c["title"]!));
        Assert.Empty(await world.RowsAsync(provider, parameters, ("ref", "core:model:shop.none@stored"), ("section", "form"), ("show", "lines")));
    }

    [Fact]
    public async Task What_a_shared_piece_writes_is_shown_and_an_edit_is_written_out_where_it_was_made()   // SCRUM-1497
    {
        var world = await NewAsync(("model", """
            { "model": { "module": "shop", "slug": "order" },
              "shared": { "names": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } }, { "slug": "name", "type": "text", "title": { "en": "Name", "fa": "نام" } } ],
                          "values": { "columns": [ "code", "name" ] } },
              "fields": [ { "use": "names" } ],
              "list": { "order": { "use": "values" }, "order-old": { "use": "values" } } }
            """));
        async Task<IEnumerable<string>> ColumnsAsync(string list) => (await world.RowsAsync(new DefinitionLinesProvider(world.Scopes), new(), ("ref", Stored), ("section", "list"),
            ("view", list), ("show", "lines"))).Select(c => (string)c["title"]!);
        Assert.Equal(["Code", "Name"], await ColumnsAsync("order"));
        Done(await world.Designer.RemoveLineAsync(Stored + "|/list/order/columns|1", User));
        Assert.Equal(["Code"], await ColumnsAsync("order"));
        Assert.Equal(["Code", "Name"], await ColumnsAsync("order-old"));
        var stored = await world.DraftAsync("model");
        Assert.Equal("""{"order":{"columns":["code"]},"order-old":{"use":"values"}}""", stored["list"]!.ToJsonString());
        Assert.Equal("""[{"use":"names"}]""", stored["fields"]!.ToJsonString());
        Assert.Equal(["names", "values"], ((JsonObject)stored["shared"]!).Select(p => p.Key));
        Done(await world.Designer.SetScalarAsync(Stored, "/shared/values/columns/1", "code", "text", User));   // the piece itself: every place that uses it follows
        Assert.Equal(["Code", "Code"], await ColumnsAsync("order-old"));
        Assert.Equal("""{"use":"values"}""", (await world.DraftAsync("model"))["list"]!["order-old"]!.ToJsonString());
    }

    [Fact]
    public async Task A_form_that_was_just_added_takes_its_first_field_and_makes_a_new_record()
    {
        var world = await NewAsync(("model", """
            { "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } } ],
              "form": { "orders": { "title": { "en": "Order", "fa": "سفارش" } }, "change": { "edit": {}, "name": { "en": "Change", "fa": "تغییر" } } } }
            """));
        foreach (var form in new[] { "orders", "change" }) Done(await world.Designer.AddLineAsync(Stored, $"/form/{form}/fields", "code", null, User));
        var forms = (await world.DraftAsync("model"))["form"]!;
        Assert.Equal("code", (string?)forms["orders"]!["fields"]![0]);
        Assert.NotNull(forms["orders"]!["create"]);
        Assert.Null(forms["change"]!["create"]);
    }

    [Fact]
    public async Task A_list_that_was_just_added_takes_its_first_column()
    {
        var world = await NewAsync(("model", """
            { "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } } ],
              "list": { "order": { "title": { "en": "Orders", "fa": "سفارش‌ها" } } } }
            """));
        Task<List<JsonObject>> ShownAsync(string show) => world.RowsAsync(new DefinitionLinesProvider(world.Scopes), new(), ("ref", Stored), ("section", "list"), ("show", show));
        Assert.Empty(await ShownAsync("lines"));
        Assert.Equal("Code", (string?)Assert.Single(await ShownAsync("rest"))["title"]);
        Done(await world.Designer.AddLineAsync(Stored, "/list/order/columns", "code", null, User));
        Assert.Equal("Code", (string?)Assert.Single(await ShownAsync("lines"))["title"]);
        Assert.Contains(DefinitionSections.Expand("model", "shop.order", await world.DraftAsync("model")).Definitions, d => (d.Kind, d.Key) == ("data-source", "order-grid"));   // its page reads them
        Assert.False((await world.Designer.AddLineAsync(Stored, "/list/order/other", "code", null, User)).Success);
        Assert.Contains("order", (await world.Designer.KeyOptionsAsync("page", reference: Stored)).Select(o => o.Value));   // a place of the menu may open it at once
        Assert.Contains("kpi-tile", (await world.Designer.ComponentOptionsAsync("en")).Select(o => o.Value));
    }

    [Theory]
    [InlineData("""[ "date" ]""", "date", "true")]
    [InlineData("""[ { "name": "code", "where": { "date.year": 2 } } ]""", "date", "true")]
    [InlineData("""[ { "name": "code", "type": "date" } ]""", "due-date", "")]
    public async Task A_field_that_a_list_names_keeps_its_slug_when_its_name_changes(string columns, string expected, string named)
    {
        var world = await NewAsync(("model", $$"""
            { "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "code", "type": "text" }, { "slug": "date", "type": "date" } ],
              "list": { "orders": { "title": { "en": "Orders", "fa": "سفارش‌ها" }, "rows": {}, "columns": {{columns}} } } }
            """));
        Assert.Equal(named, ((FieldItemValues)(await world.Designer.SlugItemAsync(Model, "fields", "date"))[0]).Named);
        Done(await world.Designer.SaveModelFieldAsync(Model, new ModelFieldInput("date", "due-date", "Due date", "سررسید", Type: "date"), User));
        Assert.Equal(["code", expected], Slug.SlugsIn((await world.DraftAsync("model"))["fields"]));
        Assert.Equal(named.Length == 0, (await world.Designer.RemoveItemAsync(Model, "fields", expected, User)).Success);
    }

    [Fact]
    public async Task A_field_and_a_line_without_a_text_show_the_one_their_name_gives()   // SCRUM-1443
    {
        var world = await NewAsync(("model", """
            { "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "status", "type": "text" } ],
              "form": { "order": { "title": { "en": "Order", "fa": "سفارش" }, "fields": [ "status", "projectId", { "field": "status", "name": "reason" } ] } } }
            """));
        var cards = await world.RowsAsync(new DefinitionCardsProvider(world.Scopes), new() { ["url"] = "/f/field?slug={slug}" }, ("ref", Model), ("list", "fields"));
        Assert.Equal("Status", (string?)Assert.Single(cards)["title"]);
        var form = await world.RowsAsync(new DefinitionLinesProvider(world.Scopes), new(), ("ref", Stored), ("section", "form"), ("show", "lines"));
        Assert.Equal(["Status", "Project", "Status"], form.Select(c => (string)c["title"]!));
    }

    [Fact]
    public async Task The_bar_counts_changes_and_leads_to_the_page_of_the_users_after_a_publish()
    {
        var world = await NewAsync(("model", Order));
        var provider = new DefinitionStateProvider(world.Scopes);
        var parameters = new Dictionary<string, string?> { ["page"] = "core:model:{module}.{model}@stored" };
        Assert.Equal("Not published yet", (string?)Assert.Single(await world.RowsAsync(provider, parameters, ("ref", Model)))["marks"]![0]!["label"]);
        Assert.True((await world.Workbench.PublishAsync(Model, User)).Success);
        var published = Assert.Single(await world.RowsAsync(provider, parameters, ("ref", Model), ("done", "published")));
        Assert.Equal(("Order", "Published", null), ((string?)published["title"], (string?)published["marks"]![0]!["label"], (string?)published["notice"]!["url"]));   // no page shows this model: no wrong address
        Assert.True((bool)published["settled"]!);
        Done(await world.Designer.MoveToAsync(Model + "|/fields|0", 1, User));
        var changed = Assert.Single(await world.RowsAsync(provider, parameters, ("ref", Model)));
        Assert.Contains("Draft: 1 change", ((JsonArray)changed["marks"]!).Select(m => (string)m!["label"]!));
        Assert.False((bool)changed["settled"]!);
        Assert.Equal("/p/its-list", ModelUsersPage.OwnList((JsonObject)JsonNode.Parse("""{ "list": { "its-list": { "columns": [] } } }""")!));
        Assert.Null(ModelUsersPage.OwnList((JsonObject)JsonNode.Parse("""{ "list": { "its-table": { "table": "data-grid", "columns": [] } } }""")!));   // a table stands in other pages
        Assert.Equal(["work-orders", "backlog"], ModelUsersPage.InOrder(["backlog", "work-orders"], "work.work-order"));
    }
}
