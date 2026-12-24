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
        db.AddRange(Package.Where(p => p.Kind == "module").SelectMany(p => Responsibilities(JsonNode.Parse(p.PayloadJson))).Distinct(StringComparer.Ordinal)
            .Select(key => new PEMS.Domain.Entities.WorkflowActorResponsibility { ResponsibilityKey = key, DisplayName = key }));
        db.SaveChanges();
    }

    /// <summary>The keys of the responsibilities the reference rows of a module add.</summary>
    private static IEnumerable<string> Responsibilities(JsonNode? node) => node switch
    {
        JsonObject o => (o["recordType"] is JsonValue type && type.ToString() == "part-catalogue.responsibility" && o["rows"] is JsonArray rows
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
        var services = new ServiceCollection().AddSingleton(new RecordTypeRegistry(store)).BuildServiceProvider();
        var definitions = new DefinitionService(db, kinds, new DefinitionLimits(), store, null, null,
            [new ScreenFieldsCheck(db), new EntityFlowCheck(), new ModelFlowCutoverCheck(store), new ModelFlowKeyedCheck(db, services)]);
        var derived = new DerivedDefinitions(store);
        var impact = new DefinitionImpactService(db, kinds, derived);
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Definitions:ProtectedDefinitions"] = protectedDefinitions }).Build();
        return new Editor(definitions, store, db, impact, derived, new ChangeSetService(services, db, definitions, impact, store, NullLogger<ChangeSetService>.Instance, settings));
    }

    public static ChangeSetItem Item(string kind, string key)
        => Slug.TryParseKey(kind, key, out var module, out var model, out var slug)
            ? new(1, kind, module, model, slug, 2, ChangeSetItemStatus.Draft, "{}", "", null, User, DateTime.UtcNow, null, null)
            : throw new ArgumentException($"{kind} {key} is no slug address.");

    /// <summary>Opens a draft of the container (unchanged, or with <paramref name="change"/>); answers its id and revision.</summary>
    public static async Task<(int Id, long Revision)> OpenAsync(Editor e, string kind, string key, Action<JsonObject>? change = null)
    {
        var row = await e.Db.Definitions.AsNoTracking().SingleAsync(d => d.Kind == kind && d.Key == key);
        if ((await e.Definitions.GetDraftAsync(row.DefinitionId)).Success) await DiscardAsync(e, row.DefinitionId);   // a test that failed left its draft: the others still say their own result
        var draft = await e.Definitions.CreateDraftAsync(row.DefinitionId, null, (await e.Definitions.GetAsync(row.DefinitionId)).Value!.Summary.Revision, User);
        Assert.True(draft.Success, $"{kind} {key}: {draft.Code}");
        if (change is null) return (row.DefinitionId, draft.Value!.Info.Revision);
        var payload = (JsonObject)JsonNode.Parse(draft.Value!.PayloadJson)!;
        change(payload);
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
/// SCRUM-767: every shipped container can be published as it is, and what must be refused is refused at the member's own place. Before this the check of a change set ran the rules of the old flat
/// document on the container, so no screen, model or module could be published.
/// </summary>
public sealed class ShippedContainerDraftsTests(ShippedPackageWorld world) : IClassFixture<ShippedPackageWorld>
{
    private static readonly string[] Containers = ["model", "flow", "screen", "module"];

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
        Assert.True(world.Package.Count >= 800, $"only {world.Package.Count} containers were read");
        var e = world.NewEditor();
        var problems = new List<string>();
        var checkedCount = 0;
        var opened = new List<int>();
        foreach (var d in world.Package)
        {
            var (id, _) = await ShippedPackageWorld.OpenAsync(e, d.Kind, d.Key);
            opened.Add(id);
            if (SlugKinds.DefinitionKinds.Contains(d.Kind, StringComparer.Ordinal)) problems.AddRange(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item(d.Kind, d.Key)])).Findings));
            else
            {
                // a flow stays outside the change sets: it is published directly, with the same rules and the same impact check
                var answer = await e.Definitions.CheckDraftAsync(id);
                problems.AddRange((answer.Errors ?? []).Select(x => $"{d.Kind} {d.Key}: {x.Pointer} {x.Message}"));
                if (!answer.Success && answer.Errors is not { Count: > 0 }) problems.Add($"{d.Kind} {d.Key}: {answer.Code}");
                problems.AddRange((await e.Impact.PrecheckPublishAsync(id)).Items.Where(i => i.Severity == "blocked").Select(i => $"{d.Kind} {d.Key}: {i.Path} {i.Message}"));
            }
            checkedCount++;
            await ShippedPackageWorld.DiscardAsync(e, id);
            e.Db.ChangeTracker.Clear();
        }
        Assert.True(problems.Count == 0, $"{problems.Count} blocked:{Environment.NewLine}{string.Join(Environment.NewLine, problems.Take(80))}");
        Assert.Equal(world.Package.Count, checkedCount);
    }

    private static JsonObject Payload(JsonObject container, string section, string key) => (JsonObject)container[section]![key]!["payload"]!;

    [Fact]
    public async Task A_broken_member_is_refused_at_its_own_place_in_each_container_kind()
    {
        var (_, screen) = await CheckAsync("screen", "core.departments", c => Payload(c, "forms", "departments")["nonsense"] = true);
        Assert.Contains(screen, b => b.Contains("/forms/departments/payload/nonsense", StringComparison.Ordinal));

        var (_, layout) = await CheckAsync("screen", "core.departments", c => Payload(c, "pages", "departments")["layout"] = "no-such-layout");
        Assert.Contains(layout, b => b.Contains("no-such-layout", StringComparison.Ordinal));

        var (_, source) = await CheckAsync("screen", "core.departments", c => c["forms"]!["departments"]!["payload"]!["fields"]!.AsArray()
            .Add(JsonNode.Parse("""{"name":"extra","label":{"en":"Extra","fa":"اضافه"},"kind":"select","optionsFrom":"no-such-source"}""")));
        Assert.Contains(source, b => b.Contains("/references/data-source/no-such-source", StringComparison.Ordinal));

        var (_, section) = await CheckAsync("screen", "core.departments", c => c["nonsense"] = new JsonObject());
        Assert.Contains(section, b => b.Contains("/nonsense", StringComparison.Ordinal));

        var (_, model) = await CheckAsync("model", "admin.change-set", c => c["fields"]![0]!["type"] = "no-such-type");
        Assert.Contains(model, b => b.Contains("/fields/0/type", StringComparison.Ordinal));

        var (_, module) = await CheckAsync("module", "supply", c => Payload(c, "forms", "uoms")["nonsense"] = true);
        Assert.Contains(module, b => b.Contains("/forms/uoms/payload/nonsense", StringComparison.Ordinal));

        var e = world.NewEditor();
        var flow = world.Package.First(p => p.Kind == "flow" && JsonNode.Parse(p.PayloadJson)!["transitions"] is JsonArray { Count: > 0 });
        var (id, revision) = await ShippedPackageWorld.OpenAsync(e, "flow", flow.Key, c => c["transitions"] = "nonsense");
        var answer = await e.Definitions.CheckDraftAsync(id);
        Assert.False(answer.Success);
        Assert.Contains(answer.Errors!, x => x.Pointer.Contains("transitions", StringComparison.Ordinal) || x.Message.Contains("$.transitions", StringComparison.Ordinal));   // the old workflow reader names the place in its message
        Assert.Equal(DefinitionFailure.Invalid, (await e.Definitions.PublishAsync(id, revision, ShippedPackageWorld.User)).Failure);   // a flow is published directly, and the publish says the same
        await ShippedPackageWorld.DiscardAsync(e, id);
    }

    [Fact]
    public async Task A_platform_field_of_a_held_form_cannot_be_changed_taken_out_or_declared()
    {
        static JsonArray Fields(JsonObject c) => (JsonArray)Payload(c, "forms", "departments")["fields"]!;
        static JsonObject Code(JsonObject c) => Fields(c).OfType<JsonObject>().Single(f => (string?)f["name"] == "code");

        async Task<IReadOnlyList<DefinitionFieldError>> Refused(Action<JsonObject> change)
        {
            var e = world.NewEditor();
            var (id, revision) = await ShippedPackageWorld.OpenAsync(e, "screen", "core.departments", change);
            var found = await e.Definitions.CheckDraftAsync(id);
            var after = (await e.Definitions.GetDraftAsync(id)).Value!;
            Assert.Equal((revision, DefinitionStatus.Draft), (after.Info.Revision, after.Info.Status));   // the check wrote nothing
            var published = await e.Definitions.PublishAsync(id, revision, ShippedPackageWorld.User);
            Assert.Equal(DefinitionFailure.Invalid, published.Failure);
            Assert.Equal(published.Errors!, found.Errors!);                                               // and says what the publish says
            await ShippedPackageWorld.DiscardAsync(e, id);
            return found.Errors!;
        }

        Assert.Contains(await Refused(c => Code(c)["label"] = new JsonObject { ["en"] = "Mine", ["fa"] = "مال من" }), x => x.Code == "platform-field-changed" && x.Pointer.StartsWith("/forms/departments/payload/fields/", StringComparison.Ordinal));
        Assert.Contains(await Refused(c => Fields(c).Remove(Code(c))), x => x.Code == "platform-field-removed" && x.Pointer == "/forms/departments/payload/fields");
        Assert.Contains(await Refused(c => Fields(c).OfType<JsonObject>().First(f => (string?)f["name"] != "code")["owner"] = "platform"), x => x.Code == "platform-field-added");
        Assert.Contains(await Refused(c => ((JsonObject)c["forms"]!).Remove("departments")), x => x.Code == "platform-field-removed" && x.Pointer == "/forms/departments");

        var (check, blocked) = await CheckAsync("screen", "core.departments", c => Fields(c).OfType<JsonObject>().First(f => (string?)f["name"] == "name")["label"] = new JsonObject { ["en"] = "My name", ["fa"] = "نام من" });
        Assert.Empty(blocked);   // a field of the customer's may change
        Assert.Contains(check.Findings, f => f.Link == "/f/departments");                                 // the address of the changed form, and not of the unchanged page
        Assert.DoesNotContain(check.Findings, f => f.Link is "/p/departments" or "/core/departments");
    }

    [Theory]
    [InlineData("module", "warehouse", "warehouses")]
    [InlineData("screen", "core.departments", "departments")]
    public async Task A_flat_document_never_replaces_a_container_that_has_no_document_of_its_own(string kind, string key, string form)
    {
        var shipped = world.Package.Single(p => p.Kind == kind && p.Key == key).PayloadJson;
        Assert.Null(DefinitionSections.FlatOf(kind, key, shipped));
        // a valid flat document of the kind: the own document of another shipped container
        var flat = kind == "module" ? """{"enabled":true}""" : world.Package.Where(p => p.Kind == kind).Select(p => DefinitionSections.FlatOf(p.Kind, p.Key, p.PayloadJson)).First(f => f is not null)!;
        Assert.Contains(DefinitionMembers.Removed(kind, key, shipped, flat), d => (d.Kind, d.Key) == ("form", form));   // what it would take out is said

        async Task RefusedAsync(ShippedPackageWorld.Editor e, int id, long revision)
        {
            var found = Assert.Single((await e.Definitions.CheckDraftAsync(id)).Errors!);
            Assert.Equal("flat-over-container", found.Code);
            Assert.NotEqual(found.Message, found.MessageFa);
            Assert.Equal(found, Assert.Single((await e.Definitions.ValidateAsync(id, revision, ShippedPackageWorld.User)).Errors!));
            Assert.Equal(found, Assert.Single((await e.Definitions.PublishAsync(id, revision, ShippedPackageWorld.User)).Errors!));
            var blocked = (await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item(kind, key)])).Findings.Where(f => f.Severity == ChangeSetSeverities.Blocked).ToList();
            Assert.Contains(blocked, f => f.Section == ChangeSetSections.Validation && f.Message.Fa == found.MessageFa);
            Assert.Contains(blocked, f => f.Message.En.StartsWith($"/forms/{form}:", StringComparison.Ordinal));
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Definitions:ProtectedDefinitions"] = "form:" + form }).Build();
            var guard = new DefinitionPublishGuard(e.Definitions, e.Impact, configuration, NullLogger<DefinitionPublishGuard>.Instance);
            Assert.Equal(TwoPersonPublish.Message, await guard.SecondApproverAsync(id, ShippedPackageWorld.User));   // the protected form it would take out waits too
            Assert.NotEqual(PublishStages.Published, (await guard.PublishAsync(id, revision, "someone-else", acknowledge: true)).Stage);
            Assert.False((await new DefinitionWorkbench(e.Definitions, e.Impact).PublishAsync($"core:{kind}:{key}", ShippedPackageWorld.User)).Success);
            Assert.NotNull(await e.Store.GetPublishedAsync("form", form));
            await ShippedPackageWorld.DiscardAsync(e, id);
        }

        // REST: the draft is saved as it is given
        var rest = world.NewEditor();
        var (row, opened) = await ShippedPackageWorld.OpenAsync(rest, kind, key);
        var saved = await rest.Definitions.SaveDraftAsync(row, flat, "flat", opened, ShippedPackageWorld.User);
        Assert.True(saved.Success);
        await RefusedAsync(rest, row, saved.Value!.Info.Revision);

        // an import: the same item under this key
        var import = world.NewEditor();
        var made = await import.Definitions.CreateAsync(new CreateDefinition(kind, "draft-module" + (kind == "screen" ? ".flat" : "-flat"), "core", """{"en":"Flat","fa":"تخت"}""", null, flat, null), ShippedPackageWorld.User);
        var draft = (await import.Definitions.GetDraftAsync(made.Value!.Summary.Id)).Value!;
        var imported = await import.Definitions.ImportAsync(new DefinitionPackage(DefinitionPackage.CurrentFormat, DateTime.UtcNow,
            [new DefinitionPackageItem(kind, key, "core", """{"en":"Flat","fa":"تخت"}""", null, draft.PayloadJson, draft.Info.ContentHash, 1)]), ShippedPackageWorld.User);
        Assert.True(imported.Success, imported.Errors?.FirstOrDefault()?.Message ?? imported.Code);
        await RefusedAsync(import, row, (await import.Definitions.GetDraftAsync(row)).Value!.Info.Revision);

        // the workbench does not even save it
        var bench = world.NewEditor();
        var told = await new DefinitionWorkbench(bench.Definitions, bench.Impact).SaveDraftAsync(kind, key, "core", flat, "flat", ShippedPackageWorld.User);
        Assert.False(told.Success);
        Assert.NotEqual(told.Message, told.MessageFa);
        Assert.False((await bench.Definitions.GetDraftAsync(row)).Success);
    }

    [Fact]
    public async Task A_shipped_form_cannot_be_taken_over_by_another_container()
    {
        var departments = JsonNode.Parse(world.Package.Single(p => p.Kind == "screen" && p.Key == "core.departments").PayloadJson)!["forms"]!;
        var e = world.NewEditor();
        var (id, revision) = await ShippedPackageWorld.OpenAsync(e, "module", "ai", c =>
        {
            var form = departments["departments"]!.DeepClone();
            var fields = (JsonArray)form["payload"]!["fields"]!;
            fields.Remove(fields.OfType<JsonObject>().Single(f => (string?)f["name"] == "code"));
            if (c["forms"] is not JsonObject forms) c["forms"] = forms = new JsonObject();
            forms["departments"] = form;
        });
        var found = (await e.Definitions.CheckDraftAsync(id)).Errors!;
        Assert.Contains(found, x => x.Code == "duplicate-key" && x.Pointer == "/forms/departments");
        Assert.Contains(found, x => x.Code == "platform-field-removed" && x.Pointer == "/forms/departments/payload/fields");
        Assert.Equal(found, (await e.Definitions.PublishAsync(id, revision, ShippedPackageWorld.User)).Errors!);
        Assert.Contains(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("module", "ai")])).Findings), b => b.Contains("screen core.departments", StringComparison.Ordinal));
        await ShippedPackageWorld.DiscardAsync(e, id);

        // a form without platform fields may move, when the same set takes it out of its place
        var set = world.NewEditor();
        var (there, _) = await ShippedPackageWorld.OpenAsync(set, "screen", "core.departments", c => ((JsonObject)c["forms"]!).Remove("departments-import"));
        var (here, _) = await ShippedPackageWorld.OpenAsync(set, "module", "ai", c =>
        {
            if (c["forms"] is not JsonObject forms) c["forms"] = forms = new JsonObject();
            forms["departments-import"] = departments["departments-import"]!.DeepClone();
        });
        Assert.NotEmpty(Blocked((await set.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("module", "ai")])).Findings));
        Assert.Empty(Blocked((await set.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("module", "ai"), ShippedPackageWorld.Item("screen", "core.departments")])).Findings));
        await ShippedPackageWorld.DiscardAsync(set, there, here);
    }

    [Fact]
    public async Task What_a_draft_takes_out_is_refused_while_it_is_used_and_told_when_it_is_not()
    {
        // the grid source of the page, taken out: the container's own page still names it
        var (_, own) = await CheckAsync("screen", "core.departments", c => ((JsonObject)c["sources"]!).Remove("departments-grid"));
        Assert.Contains(own, b => b.Contains("departments-grid", StringComparison.Ordinal));

        // a form without platform fields: its stored values would have no place
        var (form, _) = await CheckAsync("screen", "core.departments", c => ((JsonObject)c["forms"]!).Remove("departments-import"));
        var finding = Assert.Single(form.Findings, f => f.Severity == ChangeSetSeverities.Blocked && f.Message.En.StartsWith("/forms/departments-import:", StringComparison.Ordinal));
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
        // the keys the package's own screens name and nothing stores: each must be derived, or the check of every shipped container above is green for another reason
        var named = (await e.Db.DefinitionReferences.AsNoTracking().Where(r => r.ToKind == "action").Select(r => r.ToKey).Distinct().ToListAsync());
        const string model = "maturity.criterion", save = model + ".save";
        Assert.Null(await e.Store.GetPublishedAsync("action", save));
        Assert.True(await e.Derived.ExistsAsync("action", save, none));
        Assert.True(await e.Derived.ExistsAsync("page", model, none));
        Assert.False(await e.Derived.ExistsAsync("action", "no-such.model.save", none));
        Assert.False(await e.Derived.ExistsAsync("action", "departments-explode", none));
        Assert.False(await e.Derived.ExistsAsync("layout", model, none));

        // a conventional action of a record type: there while its record type is, and not when a draft takes the record type out
        var conventional = new List<(string Key, string Type)>();
        foreach (var k in named)
            if (ActionConventions.TryParse(k, out var type, out _) && await e.Store.GetPublishedAsync("action", k) is null && await e.Store.GetPublishedAsync("record-type", type) is not null) conventional.Add((k, type));
        var (action, recordType) = conventional.First();
        Assert.True(await e.Derived.ExistsAsync("action", action, none));
        var holder = world.Package.Single(p => p.Kind == "model" && (string?)JsonNode.Parse(p.PayloadJson)!["model"]?["origin"]?["key"] == recordType && (string?)JsonNode.Parse(p.PayloadJson)!["model"]?["origin"]?["kind"] == "record-type");
        var without = (JsonObject)JsonNode.Parse(holder.PayloadJson)!;
        without.Remove("model");
        var gone = new DraftedDefinitions([new DraftedRow("model", holder.Key, "core", 2, null, holder.PayloadJson, without.ToJsonString())]);
        Assert.True(gone.Removes("record-type", recordType));
        Assert.False(await e.Derived.ExistsAsync("action", action, gone));
    }

    [Fact]
    public async Task A_new_form_and_the_page_that_opens_it_pass_in_one_draft_or_in_two_drafts_of_one_set()
    {
        static JsonObject Extra() => (JsonObject)JsonNode.Parse("""
            {"version":1,"title":{"en":"Extra","fa":"اضافه"},"payload":{"kind":"options","source":"departments"}}
            """)!;
        static void Field(JsonObject c) => ((JsonArray)c["forms"]!["departments"]!["payload"]!["fields"]!)
            .Add(JsonNode.Parse("""{"name":"extra","label":{"en":"Extra","fa":"اضافه"},"kind":"select","optionsFrom":"departments-extra"}"""));
        var template = world.Package.Select(p => JsonNode.Parse(p.PayloadJson)!["sources"] as JsonObject).OfType<JsonObject>().SelectMany(s => s).First(s => (string?)s.Value!["payload"]!["kind"] == "static" || s.Value!["payload"]!["options"] is not null).Value!;
        JsonObject Source() { var x = Extra(); x["payload"] = template["payload"]!.DeepClone(); return x; }

        var (_, alone) = await CheckAsync("screen", "core.departments", Field);
        Assert.Contains(alone, b => b.Contains("departments-extra", StringComparison.Ordinal));
        var (_, together) = await CheckAsync("screen", "core.departments", c => { Field(c); ((JsonObject)c["sources"]!)["departments-extra"] = Source(); });
        Assert.Empty(together);

        var e = world.NewEditor();
        var (first, _) = await ShippedPackageWorld.OpenAsync(e, "screen", "core.departments", Field);
        var (second, _) = await ShippedPackageWorld.OpenAsync(e, "module", "supply", c =>
        {
            if (c["sources"] is not JsonObject sources) c["sources"] = sources = new JsonObject();
            sources["departments-extra"] = Source();
        });
        Assert.NotEmpty(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("screen", "core.departments")])).Findings));   // the other draft is not in this set
        Assert.Empty(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("screen", "core.departments"), ShippedPackageWorld.Item("module", "supply")])).Findings));
        await ShippedPackageWorld.DiscardAsync(e, first, second);
    }

    [Fact]
    public async Task A_parent_is_there_as_a_container_and_missing_when_it_is_only_a_draft_outside_the_set()
    {
        var e = world.NewEditor();
        Assert.Null(await e.Store.GetPublishedAsync("module", "warehouse"));   // a module without settings is not served as itself
        var title = """{"en":"New","fa":"نو"}""";
        async Task<int> Create(string kind, string key, string payload)
        {
            var made = await e.Definitions.CreateAsync(new CreateDefinition(kind, key, "core", title, null, payload, "new"), ShippedPackageWorld.User);
            Assert.True(made.Success, made.Errors?.FirstOrDefault()?.Message ?? made.Code);
            return made.Value!.Summary.Id;
        }
        const string fields = """{"fields":[{"slug":"code","type":"text","title":{"en":"Code","fa":"کد"},"maxLength":20}]}""";
        var held = await Create("model", "warehouse.draft-parent", fields);
        var orphan = await Create("model", "draft-module.thing", fields);
        var module = await Create("module", "draft-module", """{"enabled":true}""");

        Assert.Empty(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("model", "warehouse.draft-parent")])).Findings));
        Assert.Contains(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("model", "draft-module.thing")])).Findings), b => b.Contains("draft-module", StringComparison.Ordinal));
        Assert.Empty(Blocked((await e.Sets.CheckDraftsAsync([ShippedPackageWorld.Item("module", "draft-module"), ShippedPackageWorld.Item("model", "draft-module.thing")])).Findings));
        await ShippedPackageWorld.DiscardAsync(e, held, orphan, module);
    }

    [Fact]
    public async Task The_schema_plan_gets_the_old_document_of_a_model_and_nothing_of_a_container_without_one()
    {
        var (own, _) = await CheckAsync("model", "admin.change-set", null);
        var model = Assert.Single(own.Models);
        Assert.Equal(["admin"], own.Modules);
        var table = ModelTable.From(model)!;
        Assert.NotEmpty(table.Fields);
        Assert.Contains("indexes", model.PayloadJson, StringComparison.Ordinal);   // in the container it stands under storage, where the schema does not look
        Assert.Equal(table.Fields.Select(f => f.Slug), ModelTable.From(new PublishedDefinition("model", "admin.change-set", "core", 1, ShippedDefinitions.Payload("model", "admin.change-set").ToJsonString(), ""))!.Fields.Select(f => f.Slug));

        foreach (var (kind, key) in new[] { ("model", "core.avl-entry"), ("module", "warehouse"), ("screen", "core.departments") })
        {
            var (check, blocked) = await CheckAsync(kind, key, null);
            Assert.Empty(blocked);
            Assert.Empty(check.Models);
            Assert.Empty(check.Modules);
        }
    }

    [Fact]
    public async Task A_protected_member_waits_for_a_second_person_only_when_the_draft_changes_it()
    {
        static void Label(JsonObject c) => Payload(c, "forms", "departments")["fields"]!.AsArray().OfType<JsonObject>().First(f => (string?)f["name"] == "name")["label"] = new JsonObject { ["en"] = "My name", ["fa"] = "نام من" };
        var item = ShippedPackageWorld.Item("screen", "core.departments");
        async Task<(ChangeSetOutcome? Set, string? Guard)> Ask(string setting, string actor)
        {
            var e = world.NewEditor(setting);
            var (id, _) = await ShippedPackageWorld.OpenAsync(e, "screen", "core.departments", Label);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Definitions:ProtectedDefinitions"] = setting }).Build();
            var guard = await new DefinitionPublishGuard(e.Definitions, e.Impact, configuration, NullLogger<DefinitionPublishGuard>.Instance).SecondApproverAsync(id, actor);
            var set = await e.Sets.SecondPersonAsync([item], actor);
            await ShippedPackageWorld.DiscardAsync(e, id);
            return (set, guard);
        }

        var (refused, reason) = await Ask("form:departments", ShippedPackageWorld.User);
        Assert.False(refused!.Ok);
        Assert.Contains("form departments", refused.Message.En, StringComparison.Ordinal);
        Assert.NotEqual(refused.Message.En, refused.Message.Fa);
        Assert.Equal(TwoPersonPublish.Message, reason);
        Assert.Equal((null, null), await Ask("form:departments", "someone-else"));
        Assert.Equal((null, null), await Ask("page:departments", ShippedPackageWorld.User));       // the page is protected, the draft does not touch it
        Assert.Equal((null, null), await Ask("", ShippedPackageWorld.User));
        var (screenSet, screenGuard) = await Ask("screen:core.departments", ShippedPackageWorld.User);
        Assert.Null(screenSet);                                                                   // a screen itself has no second person in a change set, as before
        Assert.Equal(TwoPersonPublish.Message, screenGuard);
    }

    [Fact]
    public async Task A_good_container_stays_published_after_the_smoke_check_and_the_workbench_keeps_the_second_person()
    {
        // a model whose forms post to conventional actions: the smoke check asks the same references again once it is published
        var e = world.NewEditor();
        var (id, revision) = await ShippedPackageWorld.OpenAsync(e, "model", "core.avl-entry");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        var result = await new DefinitionPublishGuard(e.Definitions, e.Impact, configuration, NullLogger<DefinitionPublishGuard>.Instance).PublishAsync(id, revision, ShippedPackageWorld.User, acknowledge: false);
        Assert.Equal(PublishStages.Published, result.Stage);
        Assert.NotNull(await e.Store.GetPublishedAsync("record-type", "avl-entry"));

        // the workbench: the author of a change to a protected member waits, a change of another member of the container does not
        static void Label(JsonObject c) => Payload(c, "forms", "departments")["fields"]!.AsArray().OfType<JsonObject>().First(f => (string?)f["name"] == "name")["label"] = new JsonObject { ["en"] = "My name", ["fa"] = "نام من" };
        var protect = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Definitions:ProtectedDefinitions"] = "form:departments" }).Build();
        var screen = world.NewEditor();
        var (draft, _) = await ShippedPackageWorld.OpenAsync(screen, "screen", "core.departments", Label);
        var refused = await new DefinitionWorkbench(screen.Definitions, screen.Impact, protect).PublishAsync("core:screen:core.departments", ShippedPackageWorld.User);
        Assert.Equal((false, TwoPersonPublish.Message), (refused.Success, refused.Error));
        await ShippedPackageWorld.DiscardAsync(screen, draft);
    }

    [Fact]
    public async Task Opening_and_saving_the_settings_of_a_shipped_module_changes_nothing()
    {
        var e = world.NewEditor();
        var designer = new KindDesigner(e.Definitions);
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
