using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Seed;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-767: the shipped package, container by container, in an in-memory database with the product's own kinds, keyed checks, impact check and change set check. Shipped once for the class.</summary>
public sealed class ShippedPackageWorld
{
    public const string User = "editor";
    private readonly string _database = "shipped-" + Guid.NewGuid();
    private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());

    public IReadOnlyList<ShippedDefinition> Package { get; } = SystemDefinitionSeeder.LoadContainers(ShippedDefinitions.Folder);
    public DefinitionShipResult Shipped { get; }

    public ShippedPackageWorld()
    {
        Shipped = NewEditor().Definitions.ShipAsync(Package, "system").GetAwaiter().GetResult();
        // a start adds the reference rows of the modules after the definitions; a flow names its owners by these responsibilities
        using var db = PemsDbContextFactory.CreateInMemory(_database);
        db.AddRange(Package.Where(p => p.Kind == "module").SelectMany(p => Responsibilities(SeedRows.Whole((JsonObject)JsonNode.Parse(p.PayloadJson)!))).Distinct(StringComparer.Ordinal)
            .Select(key => new PEMS.Domain.Entities.WorkflowActorResponsibility { ResponsibilityKey = key, DisplayName = key }));
        db.SaveChanges();
    }

    /// <summary>The keys of the responsibilities the reference rows of a module add.</summary>
    private static IEnumerable<string> Responsibilities(JsonNode? node) => node switch
    {
        JsonObject o => (o["model"] is JsonValue type && type.ToString() == "part-catalogue.responsibility" && o["rows"] is JsonArray rows
            ? rows.Select(r => r?["values"]?["responsibility-key"]?.ToString()).OfType<string>() : []).Concat(o.SelectMany(p => Responsibilities(p.Value))),
        JsonArray a => a.SelectMany(Responsibilities),
        _ => [],
    };

    public sealed record Editor(DefinitionService Definitions, DefinitionStore Store, PEMSDbContext Db, DefinitionImpactService Impact, DerivedDefinitions Derived, ChangeSetService Sets);

    public Editor NewEditor(string? protectedDefinitions = null)
    {
        var db = PemsDbContextFactory.CreateInMemory(_database);
        var store = new DefinitionStore(db, _cache);
        var registry = new PemsComponentRegistry();
        var kinds = ShippedKinds.Build(registry, new ComponentManifestCatalog(registry));
        var services = new ServiceCollection().AddSingleton(new RecordModelRegistry(store)).BuildServiceProvider();
        var definitions = new DefinitionService(db, kinds, new DefinitionLimits(), store, null, null,
            [new ScreenFieldsCheck(db), new EntityFlowCheck(), new ModelFlowCutoverCheck(), new ModelFlowKeyedCheck(db, services), .. ModelChecks(store)]);
        var derived = new DerivedDefinitions(store);
        var impact = new DefinitionImpactService(db, kinds, derived);
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Definitions:ProtectedDefinitions"] = protectedDefinitions }).Build();
        return new Editor(definitions, store, db, impact, derived, new ChangeSetService(services, db, definitions, impact, store, NullLogger<ChangeSetService>.Instance, settings));
    }

    /// <summary>The checks of the program that know the models with a fixed access and the columns two models share.</summary>
    public static IEnumerable<IDefinitionKeyedCheck> ModelChecks(IDefinitionStore store)
        => [new FixedModelCheck(FixedModels.Shipped), new OwnColumnCheck(store), new OpenWriteCheck(store), .. FixedPartCheck.Kinds.Select(kind => new FixedPartCheck(kind, FixedModels.Shipped))];

    /// <summary>The row that is stored for a definition: itself, or the module a screen stands in.</summary>
    public static (string Kind, string Key) Row(string kind, string key) => NestedDefinitions.HomeOf(kind, key) ?? (kind, key);

    /// <summary>The payload of a definition in the payload of its <see cref="Row"/>.</summary>
    public static JsonObject In(JsonObject payload, string kind, string key)
        => Row(kind, key) == (kind, key) ? payload : NestedDefinitions.In(Row(kind, key).Kind, payload).Single(n => n.Nest.Key == key).Payload;

    public static ChangeSetItem Item(string kind, string key) => ItemOf(Row(kind, key));

    private static ChangeSetItem ItemOf((string Kind, string Key) row) => ItemOf(row.Kind, row.Key);

    /// <summary>The item of a row that is stored under this very name.</summary>
    public static ChangeSetItem ItemOf(string kind, string key)
        => Slug.TryParseKey(kind, key, out var module, out var model, out var slug)
            ? new(1, kind, module, model, slug, 2, ChangeSetItemStatus.Draft, "{}", null, User, DateTime.UtcNow, null, null)
            : throw new ArgumentException($"{kind} {key} is no slug address.");

    /// <summary>Opens a draft of the container (unchanged, or with <paramref name="change"/>); answers its id and revision.</summary>
    public static async Task<(int Id, long Revision)> OpenAsync(Editor e, string kind, string key, Action<JsonObject>? change = null)
    {
        var of = Row(kind, key);
        var row = await e.Db.Definitions.AsNoTracking().SingleAsync(d => d.Kind == of.Kind && d.Key == of.Key);
        if ((await e.Definitions.GetDraftAsync(row.DefinitionId)).Success) await DiscardAsync(e, row.DefinitionId);   // a test that failed left its draft: the others still say their own result
        var draft = await e.Definitions.CreateDraftAsync(row.DefinitionId, null, (await e.Definitions.GetAsync(row.DefinitionId)).Value!.Summary.Revision, User);
        Assert.True(draft.Success, $"{kind} {key}: {draft.Code}");
        if (change is null) return (row.DefinitionId, draft.Value!.Info.Revision);
        var payload = (JsonObject)JsonNode.Parse(draft.Value!.PayloadJson)!;
        change(In(payload, kind, key));
        var saved = await e.Definitions.SaveDraftAsync(row.DefinitionId, payload.ToJsonString(), "edit", draft.Value.Info.Revision, User);
        Assert.True(saved.Success, $"{kind} {key}: {saved.Code} {saved.Errors?.FirstOrDefault()?.Message}");
        return (row.DefinitionId, saved.Value!.Info.Revision);
    }

    public static async Task DiscardAsync(Editor e, params int[] ids)
    {
        foreach (var id in ids)
        {
            var gone = await e.Definitions.DiscardDraftAsync(id, (await e.Definitions.GetDraftAsync(id)).Value!.Info.Revision, User);
            Assert.True(gone.Success || gone.Code == "only-version", gone.Code);   // a definition that was never published keeps its draft
        }
    }
}

/// <summary>
/// SCRUM-767: every shipped container can be published as it is, and what must be refused is refused at the member's own place.
/// </summary>
public sealed class ShippedContainerDraftsTests(ShippedPackageWorld world) : IClassFixture<ShippedPackageWorld>
{
    private static readonly string[] Containers = ["model", "module"];   // a workflow stands in its model, a screen in its module

    private static List<string> Blocked(IEnumerable<ChangeSetFinding> findings) => findings.Where(f => f.Severity == ChangeSetSeverities.Blocked).Select(f => $"{f.Item}: [{f.Section}] {f.Message.En}").ToList();

    /// <summary>Opens the changed draft, gives its findings, and discards it, so the tests of the class do not meet.</summary>
    private async Task<(DraftsCheck Check, List<string> Blocked)> CheckAsync(string kind, string key, Action<JsonObject>? change)
    {
        var e = world.NewEditor();
        var (id, _) = await ShippedPackageWorld.OpenAsync(e, kind, key, change);
        try
        {
            var check = await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item(kind, key)]);
            return (check, Blocked(check.Findings));
        }
        finally { await ShippedPackageWorld.DiscardAsync(e, id); }
    }

    [Fact]
    public async Task Every_shipped_container_passes_the_check_as_an_unchanged_draft()
    {
        Assert.True(world.Shipped.Ok, string.Join("; ", world.Shipped.Problems));
        Assert.All(world.Package, p => Assert.Contains(p.Kind, Containers));
        Assert.Equal(Containers.Order(StringComparer.Ordinal), world.Package.Select(p => p.Kind).Distinct().Order(StringComparer.Ordinal));
        Assert.True(world.Package.Count >= 500, $"only {world.Package.Count} containers were read");
        var e = world.NewEditor();
        var problems = new List<string>();
        var checkedCount = 0;
        var opened = new List<int>();
        var taken = world.Package.Where(d => Batch.Takes(d.Key)).ToList();
        foreach (var d in taken)
        {
            var (id, _) = await ShippedPackageWorld.OpenAsync(e, d.Kind, d.Key);
            opened.Add(id);
            problems.AddRange(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item(d.Kind, d.Key)])).Findings));
            checkedCount++;
            await ShippedPackageWorld.DiscardAsync(e, id);
            e.Db.ChangeTracker.Clear();
        }
        Assert.True(problems.Count == 0, $"{problems.Count} blocked:{Environment.NewLine}{string.Join(Environment.NewLine, problems.Take(80))}");
        Assert.Equal(taken.Count, checkedCount);
    }

    private static JsonObject Payload(JsonObject container, string section, string key) => (JsonObject)container[section]![key]!;   // the shipped members stand short, without a payload of their own (SCRUM-1429)

    [Fact]
    public async Task A_broken_member_is_refused_at_its_own_place_in_each_container_kind()
    {
        var (_, screen) = await CheckAsync("screen", "core.license", c => Payload(c, "forms", "license-request")["nonsense"] = true);
        Assert.Contains(screen, b => b.Contains("/forms/license-request", StringComparison.Ordinal) && b.Contains("nonsense", StringComparison.Ordinal));

        var (_, layout) = await CheckAsync("screen", "core.license", c => Payload(c, "pages", "license")["layout"] = "no-such-layout");
        Assert.Contains(layout, b => b.Contains("no-such-layout", StringComparison.Ordinal));

        var (_, source) = await CheckAsync("screen", "core.license", c => Payload(c, "forms", "license-request")["fields"]!.AsArray()
            .Add(JsonNode.Parse("""{"name":"extra","label":{"en":"Extra","fa":"اضافه"},"kind":"select","optionsFrom":"no-such-source"}""")));
        Assert.Contains(source, b => b.Contains("/references/data-source/no-such-source", StringComparison.Ordinal));

        // no shipped definition calls code that is not there: the check of every container above refuses it, so no test names deleted operations
        var (_, operation) = await CheckAsync("screen", "core.license", c => c["sources"]!["license-status"]!["action"] = "NoSuchAction");
        Assert.Contains(operation, b => b.Contains("/sources/license-status", StringComparison.Ordinal) && b.Contains("registered operation", StringComparison.Ordinal));

        var (_, section) = await CheckAsync("screen", "core.license", c => c["nonsense"] = new JsonObject());
        Assert.Contains(section, b => b.Contains("/nonsense", StringComparison.Ordinal));

        var (_, model) = await CheckAsync("model", "production.work-center", c => c["fields"]![0]!["type"] = "no-such-type");
        Assert.Contains(model, b => b.Contains("/fields/0/type", StringComparison.Ordinal));

        var (_, module) = await CheckAsync("module", "warehouse", c => c["forms"] = JsonNode.Parse("""{"warehouse-extra":{"title":{"en":"Extra","fa":"اضافه"},"fields":[{"name":"extra","label":{"en":"Extra","fa":"اضافه"}}],"nonsense":true}}"""));
        Assert.Contains(module, b => b.Contains("/forms/warehouse-extra", StringComparison.Ordinal) && b.Contains("nonsense", StringComparison.Ordinal));

        var e = world.NewEditor();
        var flow = ShippedDefinitions.Keys("flow").First(k => ShippedDefinitions.ContainerText("flow", k).Contains("\"transitions\"", StringComparison.Ordinal));
        var (id, revision) = await ShippedPackageWorld.OpenAsync(e, "flow", flow, c => c["transitions"] = "nonsense");
        var answer = await e.Definitions.CheckDraftAsync(id);
        Assert.False(answer.Success);
        Assert.Contains(answer.Errors!, x => x.Pointer.Contains("transitions", StringComparison.Ordinal) || x.Message.Contains("$.transitions", StringComparison.Ordinal));   // the place stands in the pointer or in the message
        Assert.Equal(DefinitionFailure.Invalid, (await e.Definitions.PublishAsync(id, revision, ShippedPackageWorld.User)).Failure);   // a flow is published directly, and the publish says the same
        await ShippedPackageWorld.DiscardAsync(e, id);
    }

    [Fact]
    public async Task Every_field_of_a_shipped_form_can_be_changed_and_taken_out()
    {
        static JsonArray Fields(JsonObject c) => (JsonArray)c["form"]!["departments"]!["fields"]!;
        static JsonObject Code(JsonObject c) => Fields(c).OfType<JsonObject>().Single(f => (string?)f["field"] == "code");

        foreach (var change in new Action<JsonObject>[] { c => Code(c)["label"] = new JsonObject { ["en"] = "Mine", ["fa"] = "مال من" }, c => Fields(c).Remove(Code(c)) })
        {
            var e = world.NewEditor();
            var (id, _) = await ShippedPackageWorld.OpenAsync(e, "model", "organization.department", change);
            var found = await e.Definitions.CheckDraftAsync(id);
            Assert.True(found.Success, found.Errors?.FirstOrDefault()?.Message);
            await ShippedPackageWorld.DiscardAsync(e, id);
        }

        var (check, blocked) = await CheckAsync("model", "organization.department", c => Fields(c).OfType<JsonObject>().First(f => (string?)f["field"] == "name")["label"] = new JsonObject { ["en"] = "My name", ["fa"] = "نام من" });
        Assert.Empty(blocked);   // a field of the customer's may change
        Assert.Contains(check.Findings, f => f.Link == "/f/departments");                                 // the address of the changed form, and not of the unchanged page
        Assert.DoesNotContain(check.Findings, f => f.Link is "/p/departments" or "/core/departments");
    }

    [Fact]
    public async Task A_shipped_form_cannot_be_taken_over_by_another_container()
    {
        SectionedContainer ExpandRow((string Kind, string Key) row)
            => DefinitionSections.Expand(row.Kind, row.Key, (JsonObject)JsonNode.Parse(world.Package.Single(p => p.Kind == row.Kind && p.Key == row.Key).PayloadJson)!);
        JsonObject Held(string kind, string key, string form, string of = "form") => ExpandRow(ShippedPackageWorld.Row(kind, key))
            .Definitions.Single(d => (d.Kind, d.Key) == (of, form)).Entry();
        var e = world.NewEditor();
        var (id, revision) = await ShippedPackageWorld.OpenAsync(e, "module", "ai", c =>
        {
            var form = Held("model", "organization.department", "departments");
            if (c["forms"] is not JsonObject forms) c["forms"] = forms = new JsonObject();
            forms["departments"] = form;
        });
        var found = (await e.Definitions.CheckDraftAsync(id)).Errors!;
        Assert.Contains(found, x => x.Code == "duplicate-key" && x.Pointer == "/forms/departments");
        Assert.Equal(found, (await e.Definitions.PublishAsync(id, revision, ShippedPackageWorld.User)).Errors!);
        Assert.Contains(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("module", "ai")])).Findings), b => b.Contains("model organization.department", StringComparison.Ordinal));
        await ShippedPackageWorld.DiscardAsync(e, id);

        // it may move, when the same set takes it out of its place
        var set = world.NewEditor();
        var (there, _) = await ShippedPackageWorld.OpenAsync(set, "screen", "core.license", c => ((JsonObject)c["forms"]!).Remove("license-request"));
        var (here, _) = await ShippedPackageWorld.OpenAsync(set, "module", "ai", c =>
        {
            if (c["forms"] is not JsonObject forms) c["forms"] = forms = new JsonObject();
            forms["license-request"] = Held("screen", "core.license", "license-request");
            if (c["actions"] is not JsonObject actions) c["actions"] = actions = new JsonObject();
            actions["license-request"] = Held("screen", "core.license", "license-request", "action");   // what it saves with stands in the form, and moves with it
        });
        Assert.NotEmpty(Blocked((await set.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("module", "ai")])).Findings));
        Assert.Empty(Blocked((await set.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("module", "ai"), ShippedPackageWorld.Item("screen", "core.license")])).Findings));
        await ShippedPackageWorld.DiscardAsync(set, there, here);
    }

    [Fact]
    public async Task What_a_draft_takes_out_is_refused_while_it_is_used_and_told_when_it_is_not()
    {
        // the grid source of the page, taken out: the container's own page still names it
        var (_, own) = await CheckAsync("screen", "core.license", c => ((JsonObject)c["sources"]!).Remove("license-status"));
        Assert.Contains(own, b => b.Contains("license-status", StringComparison.Ordinal));

        // its stored values would have no place
        var (form, _) = await CheckAsync("screen", "core.license", c => ((JsonObject)c["forms"]!).Remove("license-request"));
        var finding = form.Findings.First(f => f.Severity == ChangeSetSeverities.Blocked && f.Message.En.Contains("/forms/license-request:", StringComparison.Ordinal));
        Assert.NotEqual(finding.Message.En, finding.Message.Fa);
        Assert.Contains("فرم", finding.Message.Fa, StringComparison.Ordinal);

        // a seed list nothing names (the help articles of a module are such lists)
        var holder = world.Package.First(p => p.Kind == "module" && JsonNode.Parse(p.PayloadJson)!["seed"] is JsonObject { Count: > 0 });
        var list = ((JsonObject)JsonNode.Parse(holder.PayloadJson)!["seed"]!).First().Key;
        var (_, blocked) = await CheckAsync("module", holder.Key, c => ((JsonObject)c["seed"]!).Remove(list));
        Assert.Empty(blocked);
    }

    [Fact]
    public async Task A_definition_used_outside_the_draft_cannot_be_taken_out()
    {
        var e = world.NewEditor();
        // the first data source a container gives that a definition of another container uses
        var used = (await e.Db.DefinitionReferences.AsNoTracking().Include(r => r.FromVersion).Where(r => r.ToKind == "data-source").ToListAsync()).Select(r => (r.ToKey, r.FromVersion!.DefinitionId)).Distinct().ToList();
        var ids = await e.Db.Definitions.AsNoTracking().ToDictionaryAsync(d => (d.Kind, d.Key), d => d.DefinitionId);
        var (kind, key, source) = world.Package.Where(p => p.Kind != "flow")
            .SelectMany(p => (JsonNode.Parse(p.PayloadJson)!["sources"] as JsonObject ?? []).Select(s => (p.Kind, p.Key, Source: s.Key)))
            .First(x => used.Any(u => u.ToKey == x.Source && u.DefinitionId != ids[(x.Kind, x.Key)]) && used.All(u => u.ToKey != x.Source || u.DefinitionId != ids[(x.Kind, x.Key)]));
        var (_, blocked) = await CheckAsync(kind, key, c => ((JsonObject)c["sources"]!).Remove(source));
        Assert.Contains(blocked, b => b.Contains($"/sources/{source}: The data-source '{source}' was removed, but it is still used by:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_the_engines_derive_is_there_and_only_that()
    {
        var e = world.NewEditor();
        var none = DraftedDefinitions.None;
        const string model = "maturity.criterion", save = model + ".save";
        Assert.Null(await e.Store.GetPublishedAsync("action", save));
        Assert.True(await e.Derived.ExistsAsync("action", save, none));
        Assert.True(await e.Derived.ExistsAsync("page", model, none));
        Assert.False(await e.Derived.ExistsAsync("action", "no-such.model.save", none));
        Assert.False(await e.Derived.ExistsAsync("action", "departments-explode", none));
        Assert.False(await e.Derived.ExistsAsync("layout", model, none));

        // the standard action of a form that stands in a model: there while the model is, and not when a draft takes the model out
        const string holding = "organization.department", action = "departments-delete";
        Assert.False(await e.Derived.ExistsAsync("action", action, none));   // nobody uses it
        var screen = world.Package.Single(p => p.Kind == "module" && p.Key == "core");
        var whole = (JsonObject)JsonNode.Parse(screen.PayloadJson)!;
        var asking = ShippedPackageWorld.In(whole, "screen", "core.license");
        Payload(asking, "forms", "license-request").Remove("save");
        Payload(asking, "forms", "license-request")["actionKey"] = action;
        var used = new DraftedRow("module", screen.Key, "core", 2, null, screen.PayloadJson, whole.ToJsonString());
        Assert.True(await e.Derived.ExistsAsync("action", action, new DraftedDefinitions([used])));
        var holder = world.Package.Single(p => p.Kind == "model" && p.Key == holding);
        var gone = new DraftedDefinitions([used, new DraftedRow("model", holder.Key, "core", 2, null, holder.PayloadJson, "{}")]);
        Assert.True(gone.Removes("model", holder.Key));
        Assert.False(await e.Derived.ExistsAsync("action", action, gone));
    }

    [Fact]
    public async Task A_new_form_and_the_page_that_opens_it_pass_in_one_draft_or_in_two_drafts_of_one_set()
    {
        static JsonObject Source() => (JsonObject)JsonNode.Parse("""
            {"version":1,"title":{"en":"Extra","fa":"اضافه"},"payload":{"kind":"static","items":[{"value":"1","label":{"en":"One","fa":"یک"}}]}}
            """)!;
        static void Field(JsonObject c) => ((JsonArray)Payload(c, "forms", "license-request")["fields"]!)
            .Add(JsonNode.Parse("""{"name":"extra","label":{"en":"Extra","fa":"اضافه"},"kind":"select","optionsFrom":"license-extra"}"""));
        var (_, alone) = await CheckAsync("screen", "core.license", Field);
        Assert.Contains(alone, b => b.Contains("license-extra", StringComparison.Ordinal));
        var (_, together) = await CheckAsync("screen", "core.license", c => { Field(c); ((JsonObject)c["sources"]!)["license-extra"] = Source(); });
        Assert.Empty(together);

        var e = world.NewEditor();
        var (first, _) = await ShippedPackageWorld.OpenAsync(e, "screen", "core.license", Field);
        var (second, _) = await ShippedPackageWorld.OpenAsync(e, "module", "supply", c =>
        {
            if (c["sources"] is not JsonObject sources) c["sources"] = sources = new JsonObject();
            sources["license-extra"] = Source();
        });
        Assert.NotEmpty(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("screen", "core.license")])).Findings));   // the other draft is not in this set
        Assert.Empty(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("screen", "core.license"), ShippedPackageWorld.Item("module", "supply")])).Findings));
        await ShippedPackageWorld.DiscardAsync(e, first, second);
    }

    [Fact]
    public async Task A_parent_is_there_as_a_container_and_missing_when_it_is_only_a_draft_outside_the_set()
    {
        var e = world.NewEditor();
        Assert.Null(await e.Store.GetPublishedAsync("module", "production"));   // a module without settings is not served as itself
        var title = """{"en":"New","fa":"نو"}""";
        async Task<int> Create(string kind, string key, string payload)
        {
            var made = await e.Definitions.CreateAsync(new CreateDefinition(kind, key, "core", title, null, payload, "new"), ShippedPackageWorld.User);
            Assert.True(made.Success, made.Errors?.FirstOrDefault()?.Message ?? made.Code);
            return made.Value!.Summary.Id;
        }
        const string fields = """{"fields":[{"slug":"code","type":"text","title":{"en":"Code","fa":"کد"},"maxLength":20}]}""";
        var held = await Create("model", "production.draft-parent", fields);
        var orphan = await Create("model", "draft-module.thing", fields);
        var module = await Create("module", "draft-module", """{"module":{"enabled":true}}""");

        Assert.Empty(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("model", "production.draft-parent")])).Findings));
        Assert.Contains(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("model", "draft-module.thing")])).Findings), b => b.Contains("draft-module", StringComparison.Ordinal));
        Assert.Empty(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("module", "draft-module"), ShippedPackageWorld.Item("model", "draft-module.thing")])).Findings));
        await ShippedPackageWorld.DiscardAsync(e, held, orphan, module);
    }

    [Fact]
    public async Task The_schema_plan_gets_the_head_of_a_model_and_nothing_of_a_definition_without_one()
    {
        var (own, _) = await CheckAsync("model", "admin.change-set", null);
        var model = Assert.Single(own.Models);
        Assert.Equal(["admin"], own.Modules);
        var table = ModelTable.From(model)!;
        Assert.NotEmpty(table.Fields);
        Assert.Contains("indexes", model.PayloadJson, StringComparison.Ordinal);   // in the container it stands under storage, where the schema does not look
        Assert.Equal(table.Fields.Select(f => f.Slug), ModelTable.From(new PublishedDefinition("model", "admin.change-set", "core", 1, ShippedDefinitions.Payload("model", "admin.change-set").ToJsonString(), ""))!.Fields.Select(f => f.Slug));

        var (check, blocked) = await CheckAsync("module", "production", null);
        Assert.Empty(blocked);
        Assert.Empty(check.Models);
        Assert.Empty(check.Modules);
    }

    [Fact]
    public async Task A_protected_member_waits_for_a_second_person_only_when_the_draft_changes_it()
    {
        static void Label(JsonObject c) => Payload(c, "forms", "license-request")["fields"]!.AsArray().OfType<JsonObject>().First(f => (string?)f["name"] == "customerRef")["label"] = new JsonObject { ["en"] = "My name", ["fa"] = "نام من" };
        var item = ShippedPackageWorld.Item("screen", "core.license");
        async Task<(ChangeSetOutcome? Set, string? Guard)> Ask(string setting, string actor)
        {
            var e = world.NewEditor(setting);
            var (id, _) = await ShippedPackageWorld.OpenAsync(e, "screen", "core.license", Label);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Definitions:ProtectedDefinitions"] = setting }).Build();
            var guard = await new DefinitionPublishGuard(e.Definitions, e.Impact, configuration, NullLogger<DefinitionPublishGuard>.Instance).SecondApproverAsync(id, actor);
            var set = await e.Sets.SecondPersonAsync([item], actor);
            await ShippedPackageWorld.DiscardAsync(e, id);
            return (set, guard);
        }

        var (refused, reason) = await Ask("form:license-request", ShippedPackageWorld.User);
        Assert.False(refused!.Ok);
        Assert.Contains("form license-request", refused.Message.En, StringComparison.Ordinal);
        Assert.NotEqual(refused.Message.En, refused.Message.Fa);
        Assert.Equal(TwoPersonPublish.Message, reason);
        Assert.Equal((null, null), await Ask("form:license-request", "someone-else"));
        Assert.Equal((null, null), await Ask("page:license", ShippedPackageWorld.User));       // the page is protected, the draft does not touch it
        Assert.Equal((null, null), await Ask("", ShippedPackageWorld.User));
        var (screenSet, screenGuard) = await Ask("screen:core.license", ShippedPackageWorld.User);
        Assert.Null(screenSet);                                                                   // a screen itself has no second person in a change set, as before
        Assert.Equal(TwoPersonPublish.Message, screenGuard);
    }

    [Fact]
    public async Task A_good_container_stays_published_after_the_smoke_check_and_the_workbench_keeps_the_second_person()
    {
        // a model whose forms post to conventional actions: the smoke check asks the same references again once it is published
        var e = world.NewEditor();
        var (id, revision) = await ShippedPackageWorld.OpenAsync(e, "model", "erm.appetite");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Definitions:SmokeTimeoutMs"] = "60000" }).Build();   // what is checked, not how fast this machine is
        var result = await new DefinitionPublishGuard(e.Definitions, e.Impact, configuration, NullLogger<DefinitionPublishGuard>.Instance).PublishAsync(id, revision, ShippedPackageWorld.User, acknowledge: false);
        Assert.True(result.Stage == PublishStages.Published, $"{result.Stage}: {result.Reason}");
        Assert.NotNull(await e.Store.GetPublishedAsync("model", "erm.appetite"));

        // the workbench: the author of a change to a protected member waits, a change of another member of the container does not
        static void Label(JsonObject c) => Payload(c, "forms", "license-request")["fields"]!.AsArray().OfType<JsonObject>().First(f => (string?)f["name"] == "customerRef")["label"] = new JsonObject { ["en"] = "My name", ["fa"] = "نام من" };
        var protect = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Definitions:ProtectedDefinitions"] = "form:license-request" }).Build();
        var screen = world.NewEditor();
        var (draft, _) = await ShippedPackageWorld.OpenAsync(screen, "screen", "core.license", Label);
        var refused = await new DefinitionWorkbench(screen.Definitions, screen.Impact, protect).PublishAsync("core:screen:core.license", ShippedPackageWorld.User);
        Assert.Equal((false, TwoPersonPublish.Message), (refused.Success, refused.Error));
        await ShippedPackageWorld.DiscardAsync(screen, draft);
    }

    [Fact]
    public async Task Opening_and_saving_the_settings_of_a_shipped_module_changes_nothing()
    {
        var e = world.NewEditor();
        var designer = new DefinitionDesigner(e.Definitions, new NoTypeChanges());
        var modules = world.Package.Where(p => p.Kind == "module").ToList();
        Assert.True(modules.Count >= 30);
        var rows = (await designer.ModulesAsync()).ToDictionary(r => r.Module);
        foreach (var m in modules)
        {
            var off = (JsonNode.Parse(m.PayloadJson)!["module"]!["enabled"] as JsonValue)?.GetValue<bool>() == false;
            var values = Assert.Single(await designer.ModuleValuesAsync(m.Key));
            Assert.Equal(off ? "" : "true", values.Enabled);
            Assert.Equal(!off, rows[m.Key].Enabled);
            var saved = await designer.SaveModuleAsync(m.Key, values.TitleEn, values.TitleFa, values.Enabled, values.Order, values.License, ShippedPackageWorld.User);
            Assert.True(saved.Success, $"{m.Key}: {saved.Error}");
            var id = (await e.Db.Definitions.AsNoTracking().SingleAsync(d => d.Kind == "module" && d.Key == m.Key)).DefinitionId;
            var draft = (await e.Definitions.GetDraftAsync(id)).Value!;
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(m.PayloadJson), JsonNode.Parse(draft.PayloadJson)), $"{m.Key} changed: {draft.PayloadJson[..Math.Min(400, draft.PayloadJson.Length)]}");
            await ShippedPackageWorld.DiscardAsync(e, id);
        }

        // switched off: the head says so, the root of the container does not
        Assert.True((await designer.SaveModuleAsync("warehouse", "Warehouse", "انبار", "", "7", "", ShippedPackageWorld.User)).Success);
        var stored = (await e.Db.Definitions.AsNoTracking().SingleAsync(d => d.Kind == "module" && d.Key == "warehouse")).DefinitionId;
        var payload = (JsonObject)JsonNode.Parse((await e.Definitions.GetDraftAsync(stored)).Value!.PayloadJson)!;
        Assert.False(payload.ContainsKey("enabled") || payload.ContainsKey("order"));
        Assert.Equal((false, 7), ((bool)payload["module"]!["enabled"]!, (int)payload["module"]!["order"]!));
        Assert.Equal("", Assert.Single(await designer.ModuleValuesAsync("warehouse")).Enabled);
        Assert.True((await e.Definitions.CheckDraftAsync(stored)).Success);
        await ShippedPackageWorld.DiscardAsync(e, stored);
    }
}
