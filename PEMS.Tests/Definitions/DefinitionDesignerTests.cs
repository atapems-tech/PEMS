using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1259 (W2-B of SCRUM-1250): the designers of the redesign kinds edit the draft by slug: a name gives its slug, the slug is unique among its siblings only, a published item keeps its
/// slug (and a field its type), and the rows and form values the stored pages read. Real definition service over the in-memory database with the redesign kinds.
/// </summary>
public sealed class DefinitionDesignerTests
{
    private const string User = "tester";
    private const string Flow = "core:flow:shop.order";
    private const string Model = "core:model:shop.order";

    internal static async Task<(DefinitionDesigner Designer, DefinitionService Service, DefinitionWorkbench Workbench)> WorldAsync(params (string Kind, string Key, string Payload)[] definitions)
    {
        var (designer, service, workbench, _) = await CheckedWorldAsync(definitions);
        return (designer, service, workbench);
    }

    /// <summary>SCRUM-1262: the definition service runs the keyed checks (the fields of a screen against its model) on validate and publish; the check itself for the tests that call it.</summary>
    internal static async Task<(DefinitionDesigner Designer, DefinitionService Service, DefinitionWorkbench Workbench, ScreenFieldsCheck Check)> CheckedWorldAsync(
        params (string Kind, string Key, string Payload)[] definitions)
    {
        var world = new DefinitionTestWorld();
        var db = world.NewContext();
        var store = new DefinitionStore(db, new MemoryCache(new MemoryCacheOptions()));
        var kinds = new IDefinitionPart[] { new ModelDefinitionKind(), new ScreenDefinitionKind(), new ModuleDefinitionKind(), new WorkflowDefinitionPart() };
        var check = new ScreenFieldsCheck(db);
        var service = new DefinitionService(db, kinds, new DefinitionLimits(), store, null, null, [check]);
        foreach (var (kind, key, payload) in definitions)
            Assert.True((await service.CreateAsync(new CreateDefinition(kind, key, "core", """{"en":"Item","fa":"مورد"}""", null, payload, "first"), User)).Success);
        return (new DefinitionDesigner(service, new NoTypeChanges()), service, new DefinitionWorkbench(service, new DefinitionImpactService(db, [])), check);
    }

    /// <summary>The head of the open draft, as the designers read and write it.</summary>
    private static async Task<JsonObject> DraftAsync(DefinitionService service, string key, string kind = "model")
    {
        return (await ServedDefinitions.CurrentAsync(service, (await ServedDefinitions.FindAsync(service, $"core:{kind}:{key}"))!))!.Root!;
    }

    private static async Task<JsonObject> StoredAsync(DefinitionService service, string key, string kind = "model")
    {
        var item = (await service.ListAsync(new DefinitionListQuery(kind, "core", key, null, [], 1, 20))).Items.Single(d => d.Key == key);
        return (JsonObject)JsonNode.Parse((await service.GetDraftAsync(item.Id)).Value!.PayloadJson)!;
    }

    private static JsonObject Field(JsonObject model, string slug) => ((JsonArray)model["fields"]!).OfType<JsonObject>().Single(f => (string?)f["slug"] == slug);

    private const string Order = """{ "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" }, "maxLength": 20 } ] }""";

    [Fact]
    public void A_lookup_target_is_a_model_or_a_platform_table_and_has_a_name()
    {
        PublishedDefinition Model(string key, string title, string payload = "{}") => new("model", key, "core", 1, payload, "", title);
        var models = new[]
        {
            Model("work.work-order", """{"en":"Work order","fa":"دستور کار"}""", """{"fields":[{"slug":"unit","type":"lookup","target":"entity:MaterialUOM"},{"slug":"who","target": "entity:Employee"}]}"""),
        };

        Assert.All(["entity:WorkOrder", "work.work-order"], t => Assert.True(ModelTargets.IsTarget(t)));
        Assert.All([null, "", "entity:", "WorkOrder"], t => Assert.False(ModelTargets.IsTarget(t)));
        Assert.All(["entity:WorkOrder", "work.work-order"], t => Assert.Equal("دستور کار", (string?)ModelTargets.Title(t, models)["fa"]));
        Assert.Equal("Material UOM", (string?)ModelTargets.Title("entity:MaterialUOM", models));   // no model of this name: its own words
        Assert.Equal(["entity:Employee", "entity:MaterialUOM"], ModelTargets.PlatformTargets(models));
    }

    [Fact]
    public async Task A_new_field_takes_its_slug_from_the_English_name_and_the_values_of_its_type()
    {
        var (designer, service, _) = await WorldAsync(("model", "shop.order", Order));
        var done = await designer.SaveModelFieldAsync(Model, new ModelFieldInput(null, null, "Due Date", "سررسید", Type: "date", MaxLength: "12", Required: "true", ReadRoles: "Shop.Clerk, Shop.Manager"), User);
        Assert.True(done.Success, done.Error);
        var field = Field(await DraftAsync(service, "shop.order"), "due-date");
        Assert.Equal("date", (string?)field["type"]);
        Assert.Equal("سررسید", (string?)field["title"]!["fa"]);
        Assert.True((bool)field["required"]!);
        Assert.False(field.ContainsKey("maxLength"));                       // a size belongs to a text
        Assert.Equal(["Shop.Clerk", "Shop.Manager"], ((JsonArray)field["read"]!).Select(r => (string)r!));

        var lookup = await designer.SaveModelFieldAsync(Model, new ModelFieldInput(null, "customer", "Customer", "مشتری", Type: "lookup", Target: "shop.customer"), User);
        Assert.True(lookup.Success, lookup.Error);
        Assert.Equal("shop.customer", (string?)Field(await DraftAsync(service, "shop.order"), "customer")["target"]);
        Assert.Empty(new ModelDefinitionKind().Validate((await DraftAsync(service, "shop.order")).ToJsonString(), new DefinitionLimits()));
    }

    [Theory]
    [InlineData("code", "already used", "code-2")]
    [InlineData("created-at", "reserved", "created-at-2")]
    public async Task A_taken_or_reserved_slug_is_refused_with_the_free_one(string slug, string reason, string free)
    {
        var (designer, service, _) = await WorldAsync(("model", "shop.order", Order));
        var result = await designer.SaveModelFieldAsync(Model, new ModelFieldInput(null, slug, "Name", "نام", Type: "text"), User);
        Assert.False(result.Success);
        Assert.Contains(reason, result.Error);
        Assert.Contains(free, result.Error);
        Assert.Single((JsonArray)(await DraftAsync(service, "shop.order"))["fields"]!);
    }

    [Fact]
    public async Task An_edit_keeps_the_slug_removes_what_the_form_left_empty_and_a_published_field_keeps_its_type()
    {
        var (designer, service, workbench) = await WorldAsync(("model", "shop.order", Order));
        Assert.True((await workbench.PublishAsync(Model, User)).Success);
        var edit = await designer.SaveModelFieldAsync(Model, new ModelFieldInput("code", "other", "Order code", "کد سفارش", Type: "text", MaxLength: "", DefaultValue: "A-", Formula: "upper(code)", HelpEn: "Help", HelpFa: "راهنما"), User);
        Assert.True(edit.Success, edit.Error);
        var field = Field(await DraftAsync(service, "shop.order"), "code");
        Assert.Equal("Order code", (string?)field["title"]!["en"]);
        Assert.False(field.ContainsKey("maxLength"));
        Assert.Equal("A-", (string?)field["default"]);
        Assert.Equal("upper(code)", (string?)field["formula"]);

        var retype = await designer.SaveModelFieldAsync(Model, new ModelFieldInput("code", null, "Code", "کد", Type: "number"), User);
        Assert.False(retype.Success);
        Assert.Contains("Confirm", retype.Error);   // SCRUM-1418: asked, no longer refused for good
    }

    [Fact]
    public async Task SCRUM_1418_a_type_change_of_a_published_field_is_declared_and_taken_back()
    {
        var (designer, service, workbench) = await WorldAsync(("model", "shop.order", Order));
        Assert.True((await workbench.PublishAsync(Model, User)).Success);
        Task<(bool Success, string? Error)> Save(string type, string? size, string? values)
            => designer.SaveModelFieldAsync(Model, new ModelFieldInput("code", null, "Code", "کد", Type: type, MaxLength: size, Values: values), User);

        var changed = await Save("number", null, "convert");
        Assert.True(changed.Success, changed.Error);
        var entry = (await DraftAsync(service, "shop.order"))["changed"]!["code"]!;
        Assert.Equal(("text", "convert"), ((string?)entry["from"], (string?)entry["values"]));
        Assert.True((await Save("number", null, null)).Success);   // the answer stands while the type does
        Assert.False((await Save("date", null, null)).Success);
        Assert.False((await Save("date", null, "drop")).Success);

        Assert.True((await Save("text", "20", null)).Success);
        Assert.False((await DraftAsync(service, "shop.order")).ContainsKey("changed"));
        Assert.False((await Save("text", "10", null)).Success);   // a shorter size may leave values out too
        Assert.True((await Save("text", "10", "empty")).Success);
    }

    [Fact]
    public void SCRUM_1418_a_changed_field_of_an_adopted_table_leaves_its_old_column()
    {
        const string payload = """{ "adopt": { "columns": { "due": "DueText" } }, "fields": [ { "slug": "due", "type": "text" } ] }""";
        var (draft, published) = ((JsonObject)JsonNode.Parse(payload)!, (JsonObject)JsonNode.Parse(payload)!);
        DefinitionDesigner.DeclareChange(draft, published, "due", "convert");
        Assert.False(((JsonObject)draft["adopt"]!["columns"]!).ContainsKey("due"));
        Assert.Equal("""{"from":"DueText","type":"text","values":"convert"}""", draft["changed"]!["due"]!.ToJsonString());
        var again = (JsonObject)draft.DeepClone();
        DefinitionDesigner.DeclareChange(again, draft, "due", "empty");   // changed once more: it still knows its old column
        Assert.Equal("DueText", (string?)again["changed"]!["due"]!["from"]);
    }

    [Fact]
    public async Task The_choices_of_a_field_are_its_lines_and_a_number_field_says_what_the_record_keeps()
    {
        var (designer, _, workbench) = await WorldAsync(("model", "shop.order", """
            { "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } }, { "slug": "weight", "type": "number", "title": { "en": "Weight", "fa": "وزن" },
              "choices": [ { "slug": "high", "title": { "en": "High", "fa": "زیاد" }, "value": "3" } ] } ], "model": { "titleField": "code" } }
            """));
        Task<(bool Success, string? Error)> Save(string? self, string name, string type, string choices)
            => designer.SaveModelFieldAsync(Model, new ModelFieldInput(self, self, name, name, Type: type, Choices: choices), User);
        async Task<FieldItemValues> Read(string slug) => Assert.IsType<FieldItemValues>(Assert.Single(await designer.SlugItemAsync(Model, "fields", slug)));

        Assert.True((await Save(null, "Kind", "choice", "Express | فوری | \nCode | کد | code")).Success);   // a choice may share a slug with a field
        Assert.Equal(("shop", "order", "kind", "", "Express | فوری | express\nCode | کد | code"),
            (await Read("kind")) is var kind ? (kind.Module, kind.Model, kind.Self, kind.Published, kind.Choices) : default);
        var fresh = Assert.Single(await designer.SlugItemAsync(Model, "fields"));
        Assert.Equal(("", "", "code,weight,kind"), (fresh.Self, fresh.Slug, fresh.Taken));

        Assert.Contains("number", (await Save("weight", "Weight", "number", "High | زیاد | high\nLow | کم | ")).Error);
        Assert.True((await Save("weight", "Weight", "number", "High | زیاد | high | 3.0\nLow | کم |  | 1")).Success);
        Assert.Equal("High | زیاد | high | 3\nLow | کم | low | 1", (await Read("weight")).Choices);
        Assert.True((await workbench.PublishAsync(Model, User)).Success);
        Assert.Equal("true", (await Read("kind")).Published);

        Assert.False((await Save("weight", "Weight", "number", "High | زیاد | high | 4\nLow | کم | low | 1")).Success);   // records keep the 3
        Assert.True((await Save("weight", "Weight", "number", "Low | کم | low\nMiddle | میانه |  | 2")).Success);
        var weight = await Read("weight");
        Assert.Equal(("Low | کم | low | 1\nMiddle | میانه | middle | 2", "High | زیاد | high | 3"), (weight.Choices, weight.RetiredChoices));
        Assert.True((await Save("weight", "Weight", "number", weight.Choices + "\n" + weight.RetiredChoices)).Success);   // offered again
        Assert.Equal("", (await Read("weight")).RetiredChoices);
    }

    [Fact]
    public async Task SCRUM_1265_an_item_that_is_not_published_takes_the_slug_of_its_new_name_and_a_published_one_keeps_its_slug()
    {
        var (designer, service, workbench) = await WorldAsync(("model", "shop.order", """{ "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } } ], "model": { "titleField": "code" } }"""));
        Assert.True((await workbench.PublishAsync(Model, User)).Success);
        Assert.True((await designer.SaveModelFieldAsync(Model, new ModelFieldInput(null, null, "Due", "سررسید", Type: "date"), User)).Success);
        Assert.Equal("true", Assert.Single(await designer.SlugItemAsync(Model, "fields", "code")).Published);   // the edit form freezes this slug
        Assert.Equal("", Assert.Single(await designer.SlugItemAsync(Model, "fields", "due")).Published);       // and lets this one follow its name

        var renamed = await designer.SaveModelFieldAsync(Model, new ModelFieldInput("due", "due-date", "Due date", "سررسید", Type: "date"), User);
        Assert.True(renamed.Success, renamed.Error);
        Assert.Equal(["code", "due-date"], Slug.SlugsIn((await DraftAsync(service, "shop.order"))["fields"]));
        var taken = await designer.SaveModelFieldAsync(Model, new ModelFieldInput("due-date", "code", "Code", "کد", Type: "date"), User);
        Assert.False(taken.Success);
        Assert.Contains("code-2", taken.Error);
        Assert.True((await designer.SaveModelFieldAsync(Model, new ModelFieldInput("code", "number", "Number", "شماره", Type: "text"), User)).Success);
        var model = await DraftAsync(service, "shop.order");
        Assert.Equal(["code", "due-date"], Slug.SlugsIn(model["fields"]));   // published: only the title changed
        Assert.Equal("Number", (string?)Field(model, "code")["title"]!["en"]);
        Assert.Equal("code", (string?)model["titleField"]);

        // a status renamed before it is published: the transitions that leave or reach it follow
        Assert.True((await designer.CreateWorkflowAsync(Model, null, "Order life", "چرخه‌ی سفارش", User)).Success);
        Assert.True((await designer.SaveWorkflowStatusAsync(Flow, new WorkflowStatusInput(null, null, "New", "تازه", Initial: "true"), User)).Success);
        Assert.True((await designer.SaveWorkflowStatusAsync(Flow, new WorkflowStatusInput(null, null, "Done", "انجام‌شده", Final: "true"), User)).Success);
        Assert.True((await designer.SaveWorkflowTransitionAsync(Flow, new WorkflowTransitionInput(null, null, "Finish", "پایان", From: "new", To: "done"), User)).Success);
        Assert.True((await designer.SaveWorkflowStatusAsync(Flow, new WorkflowStatusInput("new", "open", "Open", "باز", Initial: "true"), User)).Success);
        var flow = await DraftAsync(service, "shop.order", "flow");
        Assert.Equal(["open", "done"], Slug.SlugsIn(flow["statuses"]));
        var finish = (JsonObject)((JsonArray)flow["transitions"]!)[0]!;
        Assert.Equal(["open"], ((JsonArray)finish["from"]!).Select(x => (string)x!));
        Assert.True((await designer.SaveWorkflowTransitionAsync(Flow, new WorkflowTransitionInput("finish", "close", "Close", "بستن", From: "open", To: "done"), User)).Success);
        Assert.Equal(["close"], Slug.SlugsIn((await DraftAsync(service, "shop.order", "flow"))["transitions"]));
    }

    [Fact]
    public async Task SCRUM_1255_a_model_gets_one_workflow_whose_statuses_and_transitions_are_named_by_slug()
    {
        var (designer, service, workbench) = await WorldAsync(("model", "shop.order", Order));
        Assert.True((await designer.CreateWorkflowAsync(Model, null, "Order life", "چرخه‌ی سفارش", User)).Success);
        var again = await designer.CreateWorkflowAsync(Model, null, "Second", "دوم", User);
        Assert.False(again.Success);
        Assert.Contains("one workflow per model", again.Error);

        Assert.True((await designer.SaveWorkflowStatusAsync(Flow, new WorkflowStatusInput(null, null, "Draft", "پیش‌نویس", Initial: "true"), User)).Success);
        Assert.True((await designer.SaveWorkflowStatusAsync(Flow, new WorkflowStatusInput(null, null, "Done", "انجام‌شده", Initial: "on", Final: "true"), User)).Success);   // the new initial one clears the first
        Assert.False((await designer.SaveWorkflowStatusAsync(Flow, new WorkflowStatusInput(null, "done", "Done", "انجام‌شده"), User)).Success);
        var bad = await designer.SaveWorkflowTransitionAsync(Flow, new WorkflowTransitionInput(null, null, "Finish", "پایان", From: "draft", To: "closed"), User);
        Assert.False(bad.Success);
        Assert.Contains("'closed'", bad.Error);
        Assert.False((await designer.SaveWorkflowTransitionAsync(Flow, new WorkflowTransitionInput(null, null, "Finish", "پایان", From: "draft", To: "done", ConditionText: "record.total >"), User)).Success);
        var done = await designer.SaveWorkflowTransitionAsync(Flow, new WorkflowTransitionInput(null, null, "Finish", "پایان", From: "draft, done", To: "done", Roles: "Shop.Manager", ConditionText: "record.total > 0"), User);
        Assert.True(done.Success, done.Error);
        Assert.True((await designer.AddWorkflowEffectAsync(Flow, new WorkflowEffectInput("finish", "notify", Roles: "Shop.Clerk", TextEn: "Done", TextFa: "انجام شد"), User)).Success);
        Assert.False((await designer.AddWorkflowEffectAsync(Flow, new WorkflowEffectInput("finish", "call"), User)).Success);   // no such kind

        var flow = await DraftAsync(service, "shop.order", "flow");
        Assert.Equal(("order-life", "order"), ((string?)flow["slug"], (string?)flow["model"]));
        var statuses = (JsonArray)flow["statuses"]!;
        Assert.False(((JsonObject)statuses[0]!).ContainsKey("initial"));
        Assert.True((bool)statuses[1]!["initial"]! && (bool)statuses[1]!["final"]!);
        Assert.Empty(new WorkflowDefinitionPart().Validate(flow.ToJsonString(), new DefinitionLimits()));

        Assert.Equal(["notify"], ((JsonArray)flow["transitions"]![0]!["effects"]!).Select(e => (string?)e!["kind"]));
        var transition = Assert.IsType<TransitionItemValues>(Assert.Single(await designer.SlugItemAsync(Flow, "transitions", "finish")));
        Assert.Equal(("draft,done", "done", "Shop.Manager", "total | more | 0"), (transition.From, transition.To, transition.Roles, transition.ConditionRows));
        Assert.Equal(["code"], (await designer.SlugOptionsAsync(Flow, "fields")).Select(o => o.Value));   // the fields of a workflow are its model's
        var published = await workbench.PublishAsync(Flow, User);
        Assert.True(published.Success, published.Error);
    }

    [Fact]
    public async Task The_field_of_an_effect_that_makes_a_record_is_chosen_from_that_record()
    {
        var (designer, _, _) = await WorldAsync(
            ("model", "shop.order", """{ "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } } ], "model": { "titleField": "code" } }"""),
            ("model", "shop.line", """{ "fields": [ { "slug": "order", "type": "lookup", "target": "shop.order", "title": { "en": "Order", "fa": "سفارش" } } ], "model": { "titleField": "order" } }"""),
            ("flow", "shop.order", """
            { "workflow": { "slug": "life", "model": "order" }, "statuses": [ { "slug": "open", "initial": true, "title": { "en": "Open", "fa": "باز" } } ],
              "transitions": [ { "slug": "split", "from": ["open"], "to": "open", "title": { "en": "Split", "fa": "تقسیم" },
                "effects": [ { "kind": "create-record", "model": "shop.line" }, { "kind": "set-field" } ] } ] }
            """));
        async Task<IEnumerable<string>> FieldsAsync(string pointer) => (await designer.SlugOptionsAsync(Flow, "fields", "en", pointer)).Select(o => o.Value);
        Assert.Equal(["order"], await FieldsAsync("/transitions/0/effects/0"));
        Assert.Equal(["code"], await FieldsAsync("/transitions/0/effects/1"));
    }

    [Fact]
    public async Task An_effect_writes_rows_of_values_as_expressions_and_refuses_what_it_cannot_keep()
    {
        var (designer, service, _) = await WorldAsync(
            ("model", "shop.order", """{ "fields": [ { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } }, { "slug": "closed-on", "type": "datetime", "title": { "en": "Closed on", "fa": "تاریخ بستن" } } ], "model": { "titleField": "code" } }"""),
            ("flow", "shop.order", """{ "workflow": { "slug": "life", "model": "order" }, "statuses": [ { "slug": "open", "initial": true, "title": { "en": "Open", "fa": "باز" } } ], "transitions": [ { "slug": "close", "from": ["open"], "to": "open", "title": { "en": "Close", "fa": "بستن" } } ] }"""));
        async Task<string?> Add(string kind, string? own = null, string? theirs = null)
            => (await designer.AddWorkflowEffectAsync(Flow, new WorkflowEffectInput("close", kind, Own: own, Target: "shop.line", Theirs: theirs), User)).Error;

        Assert.Null(await Add("set-field", "code | text | it's done\nclosed-on | now | "));
        Assert.Null(await Add("set-field", "code | nothing | "));
        Assert.Null(await Add("create-record", theirs: "order | this | \ncode | field | code\nnote | posted | note"));
        Assert.Null(await Add("update-records", theirs: "order | this | \ncloser | user | \ntotal | expression | record.code == 'A' ? 1 : 2"));
        var effects = (JsonArray)((JsonObject)((JsonArray)(await DraftAsync(service, "shop.order", "flow"))["transitions"]!)[0]!)["effects"]!;
        var expected = (JsonArray)JsonNode.Parse("""
            [{"kind":"set-field","field":"code","value":"'it\\'s done'"}, {"kind":"set-field","field":"closed-on","value":"now()"}, {"kind":"set-field","field":"code"},
            {"kind":"create-record","model":"shop.line","field":"order","values":{"code":"record.code","note":"posted.note"}},
            {"kind":"update-records","model":"shop.line","match":{"order":"id"},"set":{"closer":"user.name","total":"record.code == 'A' ? 1 : 2"}}]
            """)!;
        Assert.True(JsonNode.DeepEquals(expected, effects), effects.ToJsonString());

        // nothing is cut or half kept: the whole effect is refused
        Assert.Contains("2000", await Add("set-field", "code | text | " + new string('x', 2001)));
        Assert.Contains("code", await Add("set-field", "code | text | a\ncode | text | b"));
        Assert.Contains("code", await Add("set-field", "code | expression | record.code +"));
        Assert.NotNull(await Add("set-field"));
        Assert.NotNull(await Add("update-records", theirs: "code | text | a"));   // which records? no row says it
        Assert.Equal(5, ((JsonArray)((JsonObject)((JsonArray)(await DraftAsync(service, "shop.order", "flow"))["transitions"]!)[0]!)["effects"]!).Count);
    }

    [Fact]
    public async Task The_module_page_creates_modules_unique_system_wide_and_models_unique_within_their_module()
    {
        var (designer, service, _) = await WorldAsync(("module", "shop", """{ "module": { "enabled": true } }"""), ("model", "shop.order", Order), ("flow", "shop.order", """{ "statuses": [] }"""),
            ("screen", "shop.order.list", """{ "screen": { "purpose": "list" } }"""), ("model", "stock.item", Order));
        Assert.True((await designer.CreateModuleAsync(null, "Help desk", "میز کمک", "5", "HD-1", User)).Success);
        var taken = await designer.CreateModuleAsync("shop", "Shop", "فروشگاه", null, null, User);
        Assert.False(taken.Success);
        Assert.Contains("'shop-2' is free", taken.Error);
        Assert.False((await designer.CreateModuleAsync("admin", "Admin", "مدیریت", null, null, User)).Success);   // reserved
        Assert.False((await designer.CreateModuleAsync(null, "Bad", "بد", "-1", null, User)).Success);

        Assert.True((await designer.CreateModelAsync("help-desk", "order", "Order", "سفارش", User)).Success);   // another module may use the slug
        Assert.False((await designer.CreateModelAsync("shop", "order", "Order", "سفارش", User)).Success);
        Assert.False((await designer.CreateModelAsync("nowhere", null, "Ticket", "تیکت", User)).Success);
        var order = await StoredAsync(service, "help-desk.order");                                                      // SCRUM-1268: in sections, without a right
        Assert.Equal(["fields", "model"], order.Select(p => p.Key).Order());
        Assert.Empty(DefinitionMembers.ContainerErrors("model", order.ToJsonString(), new Dictionary<string, IDefinitionPart> { ["model"] = new ModelDefinitionKind() }, new DefinitionLimits())!);
        Assert.True((await designer.SaveModelFieldAsync("core:model:help-desk.order", new ModelFieldInput(null, null, "Subject", "موضوع", Type: "text", MaxLength: "80"), User)).Success);
        order = await StoredAsync(service, "help-desk.order");
        Assert.Equal(["subject"], Slug.SlugsIn(order["fields"]));
        Assert.Equal("order", (string?)order["model"]!["slug"]);

        var rows = await designer.ModulesAsync();
        Assert.Equal(["help-desk", "shop"], rows.Select(r => r.Module));   // the numbered one first
        var shop = Assert.Single(await designer.ModulesAsync("shop"));
        Assert.Equal((1, 1, 1, true), (shop.Models, shop.Workflows, shop.Screens, shop.Enabled));
        Assert.Equal(["shop.order"], (await designer.ModulePartsAsync("shop", "model")).Select(r => r.Key));
        var screen = Assert.Single(await designer.ModulePartsAsync("shop", "screen"));
        Assert.Equal(("order", "list"), (screen.Model, screen.Slug));
        Assert.Empty(await designer.ModulePartsAsync("shop", "page"));

        Assert.True((await designer.SaveModuleAsync("help-desk", "Service desk", "میز خدمت", "", "", "", User)).Success);
        var values = Assert.Single(await designer.ModuleValuesAsync("help-desk"));
        Assert.Equal(("Service desk", "", "", "", "order"), (values.TitleEn, values.Enabled, values.Order, values.License, values.Models));
        Assert.Contains("shop", values.Taken.Split(','));
        Assert.DoesNotContain("help-desk", values.Taken.Split(','));
        Assert.False(Assert.Single(await designer.ModulesAsync("help-desk")).Enabled);
    }

    [Fact]
    public void The_model_kind_takes_a_formula_and_the_roles_of_a_field()
    {
        var kind = new ModelDefinitionKind();
        Assert.Empty(kind.Validate("""{ "fields": [ { "slug": "total", "type": "decimal", "title": { "en": "Total", "fa": "جمع" }, "formula": "values.price * values.quantity", "read": [ "Shop.Clerk" ], "write": [ "Shop.Manager" ] } ] }""", new DefinitionLimits()));
        Assert.Contains(kind.Validate("""{ "fields": [ { "slug": "total", "type": "decimal", "title": { "en": "Total", "fa": "جمع" }, "read": "Shop.Clerk" } ] }""", new DefinitionLimits()), e => e.Pointer == "/fields/0/read");
        Assert.Contains(kind.Validate("""{ "fields": [ { "slug": "total", "type": "decimal", "title": { "en": "Total", "fa": "جمع" }, "formula": "" } ] }""", new DefinitionLimits()), e => e.Pointer == "/fields/0/formula");
    }
}
