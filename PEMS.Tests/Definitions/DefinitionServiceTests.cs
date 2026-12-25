using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>Lifecycle, concurrency, validation, rollback, references, cache stamp and packages of the definition store (SCRUM-434).</summary>
public class DefinitionServiceTests
{
    private const string User = "tester";
    private static readonly string Button = """{"label":{"en":"Save"},"tone":"primary"}""";

    private static async Task<int> CreatePublishedFormAsync(DefinitionTestWorld w, string key = "items.new")
    {
        var (s, _, _) = w.NewService();
        var created = await s.CreateAsync(DefinitionTestWorld.CreateForm(key), User);
        var draft = await s.GetDraftAsync(created.Value!.Summary.Id);
        var published = await s.PublishAsync(created.Value.Summary.Id, draft.Value!.Info.Revision, User);
        Assert.True(published.Success, string.Join(";", published.Errors?.Select(e => e.Pointer + e.Code) ?? []));
        return created.Value.Summary.Id;
    }

    [Fact]
    public async Task Create_makes_the_envelope_and_a_draft_version_one()
    {
        var (s, _, _) = new DefinitionTestWorld().NewService();
        var r = await s.CreateAsync(DefinitionTestWorld.CreateForm(), User);
        Assert.True(r.Success);
        var d = r.Value!;
        Assert.Equal(("form", "items.new", "core", DefinitionOrigin.Customer, null, true), (d.Summary.Kind, d.Summary.Key, d.Summary.AppKey, d.Summary.Origin, d.Summary.PublishedVersion, d.Summary.HasDraft));
        var v = Assert.Single(d.Versions);
        Assert.Equal((1, DefinitionStatus.Draft, 64), (v.Number, v.Status, v.ContentHash.Length));
    }

    [Theory]
    [InlineData("nope", "a.b", "/kind")]
    [InlineData("form", "Bad Key", "/key")]
    [InlineData("form", "", "/key")]
    public async Task Create_rejects_an_unregistered_kind_and_a_bad_key(string kind, string key, string pointer)
    {
        var (s, _, _) = new DefinitionTestWorld().NewService();
        var r = await s.CreateAsync(DefinitionTestWorld.CreateForm(key) with { Kind = kind }, User);
        Assert.Equal(DefinitionFailure.Invalid, r.Failure);
        Assert.Contains(r.Errors!, e => e.Pointer == pointer);
    }

    [Fact]
    public async Task Create_with_a_malformed_or_oversized_payload_is_invalid()
    {
        var w = new DefinitionTestWorld { Limits = new DefinitionLimits { MaxPayloadBytes = 50 } };
        var (s, _, _) = w.NewService();
        Assert.Contains((await s.CreateAsync(DefinitionTestWorld.CreateForm(payload: "{ not json"), User)).Errors!, e => e.Code == "malformed");
        Assert.Contains((await s.CreateAsync(DefinitionTestWorld.CreateForm(payload: "[1]"), User)).Errors!, e => e.Code == "type");
        Assert.Contains((await s.CreateAsync(DefinitionTestWorld.CreateForm(), User)).Errors!, e => e.Code == "too-large");
    }

    [Fact]
    public async Task Create_with_a_used_key_is_a_conflict()
    {
        var w = new DefinitionTestWorld();
        var (s, _, _) = w.NewService();
        Assert.True((await s.CreateAsync(DefinitionTestWorld.CreateForm(), User)).Success);
        var again = await w.NewService().Service.CreateAsync(DefinitionTestWorld.CreateForm(), User);
        Assert.Equal((DefinitionFailure.Conflict, "duplicate-key"), (again.Failure, again.Code));
    }

    [Fact]
    public async Task Payload_is_stored_canonically_so_property_order_does_not_change_the_hash()
    {
        var w = new DefinitionTestWorld();
        var (s, _, _) = w.NewService();
        var a = await s.CreateAsync(DefinitionTestWorld.CreateForm("a.one", """{"b":1,"a":{"y":2,"x":1}}"""), User);
        var b = await s.CreateAsync(DefinitionTestWorld.CreateForm("a.two", """{ "a": {"x":1, "y":2}, "b": 1 }"""), User);
        Assert.Equal(a.Value!.Versions[0].ContentHash, b.Value!.Versions[0].ContentHash);
        Assert.Equal("""{"a":{"x":1,"y":2},"b":1}""", (await s.GetDraftAsync(a.Value.Summary.Id)).Value!.PayloadJson);
    }

    [Fact]
    public async Task Saving_a_draft_needs_the_current_revision_and_resets_validation()
    {
        var w = new DefinitionTestWorld();
        var (s, _, _) = w.NewService();
        var id = (await s.CreateAsync(DefinitionTestWorld.CreateForm(), User)).Value!.Summary.Id;
        var draft = (await s.GetDraftAsync(id)).Value!;

        var validated = await s.ValidateAsync(id, draft.Info.Revision, User);
        Assert.Equal(DefinitionStatus.Validated, validated.Value!.Info.Status);

        var stale = await s.SaveDraftAsync(id, DefinitionTestWorld.Form, null, draft.Info.Revision, User);   // revision moved on after validate
        Assert.Equal(DefinitionFailure.Concurrency, stale.Failure);

        var saved = await s.SaveDraftAsync(id, DefinitionTestWorld.Form.Replace("Item form", "Item"), "edit", validated.Value.Info.Revision, User);
        Assert.True(saved.Success);
        Assert.Equal((DefinitionStatus.Draft, "edit"), (saved.Value!.Info.Status, saved.Value.Info.ChangeSummary));
        Assert.True(saved.Value.Info.Revision > validated.Value.Info.Revision);
    }

    [Fact]
    public async Task Two_users_editing_the_same_draft_second_one_is_refused()
    {
        var w = new DefinitionTestWorld();
        var id = (await w.NewService().Service.CreateAsync(DefinitionTestWorld.CreateForm(), User)).Value!.Summary.Id;
        var (a, _, _) = w.NewService();
        var (b, _, _) = w.NewService();
        var rev = (await a.GetDraftAsync(id)).Value!.Info.Revision;

        Assert.True((await a.SaveDraftAsync(id, DefinitionTestWorld.Form, "A", rev, "ann")).Success);
        var second = await b.SaveDraftAsync(id, DefinitionTestWorld.Form, "B", rev, "bob");
        Assert.Equal(DefinitionFailure.Concurrency, second.Failure);
        Assert.Equal("A", (await a.GetDraftAsync(id)).Value!.Info.ChangeSummary);
    }

    [Fact]
    public async Task A_concurrent_write_that_slips_past_the_check_is_caught_by_the_database_token()
    {
        var w = new DefinitionTestWorld();
        var id = (await w.NewService().Service.CreateAsync(DefinitionTestWorld.CreateForm(), User)).Value!.Summary.Id;
        var (s, _, db) = w.NewService();
        var rev = (await s.GetDraftAsync(id)).Value!.Info.Revision;

        // another user changes the row after this service read it but before it saves
        await using (var other = w.NewContext())
        {
            var row = await other.DefinitionVersions.FirstAsync(v => v.DefinitionId == id);
            row.Revision++;
            await other.SaveChangesAsync();
        }
        var r = await s.SaveDraftAsync(id, DefinitionTestWorld.Form, null, rev, User);
        Assert.Equal(DefinitionFailure.Concurrency, r.Failure);
    }

    [Fact]
    public async Task Validate_reports_form_errors_with_pointers_and_changes_nothing()
    {
        var w = new DefinitionTestWorld();
        var (s, _, _) = w.NewService();
        var id = (await s.CreateAsync(DefinitionTestWorld.CreateForm(payload: """{"id":"x","title":"T","action":"/x","fields":[],"submitLabel":"S","extra":1}"""), User)).Value!.Summary.Id;
        var rev = (await s.GetDraftAsync(id)).Value!.Info.Revision;
        var r = await s.ValidateAsync(id, rev, User);
        Assert.Equal(DefinitionFailure.Invalid, r.Failure);
        Assert.NotEmpty(r.Errors!);
        var again = (await s.GetDraftAsync(id)).Value!.Info;
        Assert.Equal((DefinitionStatus.Draft, rev), (again.Status, again.Revision));
    }

    [Fact]
    public async Task Form_validation_rejects_duplicate_field_names()
    {
        var (s, _, _) = new DefinitionTestWorld().NewService();
        var payload = """{"id":"i","title":"T","action":"/x","fields":[{"name":"a","label":"A"},{"name":"A","label":"B"}],"submitLabel":"S"}""";
        var id = (await s.CreateAsync(DefinitionTestWorld.CreateForm(payload: payload), User)).Value!.Summary.Id;
        var r = await s.ValidateAsync(id, (await s.GetDraftAsync(id)).Value!.Info.Revision, User);
        Assert.Contains(r.Errors!, e => e.Pointer == "/fields/1/name" && e.Code == "duplicate");
    }

    [Fact]
    public async Task Publish_makes_the_version_immutable_current_and_bumps_the_stamp()
    {
        var w = new DefinitionTestWorld();
        var id = await CreatePublishedFormAsync(w);
        var (s, _, db) = w.NewService();
        var d = (await s.GetAsync(id)).Value!;
        Assert.Equal((1, false), (d.Summary.PublishedVersion, d.Summary.HasDraft));
        Assert.Equal(DefinitionStatus.Published, d.Versions[0].Status);
        Assert.Equal(1, (await db.DefinitionStamps.SingleAsync(x => x.Kind == "form")).Value);
        Assert.Equal(DefinitionFailure.NotFound, (await s.GetDraftAsync(id)).Failure);
    }

    [Fact]
    public async Task Editing_a_published_definition_goes_through_a_new_draft_and_retires_the_old_version()
    {
        var w = new DefinitionTestWorld();
        var id = await CreatePublishedFormAsync(w);
        var (s, _, _) = w.NewService();
        var env = (await s.GetAsync(id)).Value!.Summary.Revision;

        var draft = await s.CreateDraftAsync(id, null, env, User);
        Assert.Equal((2, DefinitionStatus.Draft, 1), (draft.Value!.Info.Number, draft.Value.Info.Status, draft.Value.Info.ClonedFromNumber));
        var second = await s.CreateDraftAsync(id, null, (await s.GetAsync(id)).Value!.Summary.Revision, User);
        Assert.Equal((DefinitionFailure.Conflict, "draft-exists"), (second.Failure, second.Code));

        var edited = await s.SaveDraftAsync(id, DefinitionTestWorld.Form.Replace("Item", "Thing"), "rename", draft.Value.Info.Revision, User);
        var published = await s.PublishAsync(id, edited.Value!.Info.Revision, User);
        Assert.Equal(new[] { DefinitionStatus.Retired, DefinitionStatus.Published }, published.Value!.Versions.Select(v => v.Status));
        Assert.Equal(2, published.Value.Summary.PublishedVersion);
    }

    [Fact]
    public async Task Rollback_publishes_an_older_version_again_as_a_new_number()
    {
        var w = new DefinitionTestWorld();
        var id = await CreatePublishedFormAsync(w);
        var (s, _, _) = w.NewService();
        var d = await s.CreateDraftAsync(id, null, (await s.GetAsync(id)).Value!.Summary.Revision, User);
        var saved = await s.SaveDraftAsync(id, DefinitionTestWorld.Form.Replace("Item", "Thing"), null, d.Value!.Info.Revision, User);
        await s.PublishAsync(id, saved.Value!.Info.Revision, User);

        var env = (await s.GetAsync(id)).Value!.Summary.Revision;
        var back = await s.RollbackAsync(id, 1, env, User);
        Assert.True(back.Success);
        Assert.Equal(3, back.Value!.Summary.PublishedVersion);
        var v3 = back.Value.Versions.Single(v => v.Number == 3);
        Assert.Equal((DefinitionStatus.Published, 1), (v3.Status, v3.ClonedFromNumber));
        Assert.Equal(back.Value.Versions.Single(v => v.Number == 1).ContentHash, v3.ContentHash);
        Assert.Equal(DefinitionStatus.Retired, back.Value.Versions.Single(v => v.Number == 2).Status);
        Assert.Equal(DefinitionStatus.Retired, back.Value.Versions.Single(v => v.Number == 1).Status);   // history is never rewritten

        var again = await s.RollbackAsync(id, 3, (await s.GetAsync(id)).Value!.Summary.Revision, User);
        Assert.Equal((DefinitionFailure.Conflict, "already-published"), (again.Failure, again.Code));
        var missing = await s.RollbackAsync(id, 9, (await s.GetAsync(id)).Value!.Summary.Revision, User);
        Assert.Equal("version-not-found", missing.Code);
    }

    [Fact]
    public async Task Rollback_with_a_stale_envelope_revision_is_refused()
    {
        var w = new DefinitionTestWorld();
        var id = await CreatePublishedFormAsync(w);
        var (s, _, _) = w.NewService();
        Assert.Equal(DefinitionFailure.Concurrency, (await s.RollbackAsync(id, 1, 1, User)).Failure);
    }

    [Fact]
    public async Task Discarding_a_draft_removes_it_but_the_only_version_cannot_be_discarded()
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = w.NewService();
        var only = (await s.CreateAsync(DefinitionTestWorld.CreateForm("a.only"), User)).Value!.Summary.Id;
        var onlyRev = (await s.GetDraftAsync(only)).Value!.Info.Revision;
        Assert.Equal("only-version", (await s.DiscardDraftAsync(only, onlyRev, User)).Code);

        var id = await CreatePublishedFormAsync(w, "a.two");
        var d = await s.CreateDraftAsync(id, null, (await s.GetAsync(id)).Value!.Summary.Revision, User);
        var r = await s.DiscardDraftAsync(id, d.Value!.Info.Revision, User);
        Assert.True(r.Success);
        Assert.Single(r.Value!.Versions);
        Assert.False(r.Value.Summary.HasDraft);
    }

    [Fact]
    public async Task Publishing_a_page_checks_components_and_options_and_records_references()
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = w.NewService();
        var good = DefinitionTestWorld.Page(("save", "button", Button));
        var id = (await s.CreateAsync(new CreateDefinition("page", "orders.list", "core", "\"Orders\"", null, good, null), User)).Value!.Summary.Id;
        var rev = (await s.GetDraftAsync(id)).Value!.Info.Revision;
        var published = await s.PublishAsync(id, rev, User);
        Assert.True(published.Success, string.Join(";", published.Errors?.Select(e => e.Pointer + " " + e.Code) ?? []));
        var reference = await db.DefinitionReferences.SingleAsync(r => r.ToKind == "component");   // the layout of the page is a reference too (SCRUM-451)
        Assert.Equal(("component", "button", "renders"), (reference.ToKind, reference.ToKey, reference.Role));
    }

    [Theory]
    [InlineData("""{"layout":"l","regions":{"main":[{"id":"a","component":"nope","inputs":{}}]}}""", "/regions/main/0/component", "unknown-component")]
    [InlineData("""{"layout":"l","regions":{"main":[{"id":"a","component":"button","inputs":{"label":{"en":"x"},"bogus":1}}]}}""", "/regions/main/0/inputs/bogus", "unknown-property")]
    [InlineData("""{"layout":"l","regions":{"main":[{"id":"a","component":"button","inputs":{"label":{"en":"x"}}},{"id":"a","component":"button","inputs":{"label":{"en":"x"}}}]}}""", "/regions/main/1/id", "duplicate")]
    [InlineData("""{"layout":"l","regions":{"main":[{"id":"a","component":"button","settings":{"label":{"en":"x","fa":"x"}}}]}}""", "/regions/main/0/settings/label", "wrong-group")]   // SCRUM-1217
    [InlineData("""{"layout":"l","regions":{"main":[{"id":"a","component":"button","options":{"label":{"en":"x","fa":"x"}}}]}}""", "/regions/main/0/options", "unknown-property")]   // SCRUM-1217: no options list any more
    [InlineData("""{"regions":{"main":[]}}""", "/layout", "required")]
    [InlineData("""{"layout":"l"}""", "/regions", "required")]
    [InlineData("""{"layout":"l","regions":{"main":[]},"script":"x"}""", "/script", "unknown-property")]
    [InlineData("""{"layout":"l","regions":{"main":[{"component":"button"}]}}""", "/regions/main/0/id", "required")]
    public async Task Page_validation_points_at_the_broken_part(string payload, string pointer, string code)
    {
        var (s, _, _) = new DefinitionTestWorld().NewService();
        var id = (await s.CreateAsync(new CreateDefinition("page", "p.one", "core", "\"P\"", null, payload, null), User)).Value!.Summary.Id;
        var r = await s.ValidateAsync(id, (await s.GetDraftAsync(id)).Value!.Info.Revision, User);
        Assert.Contains(r.Errors!, e => e.Pointer == pointer && e.Code == code);
    }

    [Fact]
    public async Task A_page_may_not_exceed_the_instance_limit()
    {
        var w = new DefinitionTestWorld { Limits = new DefinitionLimits { MaxInstancesPerPage = 2 } };
        var (s, _, _) = w.NewService();
        var page = DefinitionTestWorld.Page(("a", "button", Button), ("b", "button", Button), ("c", "button", Button));
        var id = (await s.CreateAsync(new CreateDefinition("page", "p.big", "core", "\"P\"", null, page, null), User)).Value!.Summary.Id;
        var r = await s.ValidateAsync(id, (await s.GetDraftAsync(id)).Value!.Info.Revision, User);
        Assert.Contains(r.Errors!, e => e.Code == "too-many-instances");
    }

    [Fact]
    public async Task The_runtime_store_serves_only_the_published_version_and_follows_a_new_publish()
    {
        var w = new DefinitionTestWorld();
        var (s, store, _) = w.NewService();
        var created = (await s.CreateAsync(DefinitionTestWorld.CreateForm(), User)).Value!;
        Assert.Null(await store.GetPublishedAsync("form", "items.new"));          // a draft is invisible to consumers

        var rev = (await s.GetDraftAsync(created.Summary.Id)).Value!.Info.Revision;
        await s.PublishAsync(created.Summary.Id, rev, User);
        var v1 = await store.GetPublishedAsync("form", "items.new");
        Assert.Equal(1, v1!.VersionNumber);

        var d = await s.CreateDraftAsync(created.Summary.Id, null, (await s.GetAsync(created.Summary.Id)).Value!.Summary.Revision, User);
        var saved = await s.SaveDraftAsync(created.Summary.Id, DefinitionTestWorld.Form.Replace("Item", "Thing"), null, d.Value!.Info.Revision, User);
        await s.PublishAsync(created.Summary.Id, saved.Value!.Info.Revision, User);
        var v2 = await store.GetPublishedAsync("form", "items.new");                 // same instance: the publish evicted the stamp at once
        Assert.Equal((2, true), (v2!.VersionNumber, v2.PayloadJson.Contains("Thing")));
    }

    [Fact]
    public async Task Export_then_import_creates_a_draft_and_never_publishes()
    {
        var source = new DefinitionTestWorld();
        var id = await CreatePublishedFormAsync(source);
        var package = (await source.NewService().Service.ExportAsync(id, null)).Value!;
        Assert.Equal(DefinitionPackage.CurrentFormat, package.Format);

        var target = new DefinitionTestWorld();
        var (t, _, _) = target.NewService();
        var imported = await t.ImportAsync(package, User);
        Assert.Equal((1, 0), (imported.Value!.Created, imported.Value.Updated));
        var d = (await t.GetAsync(imported.Value.DefinitionIds[0])).Value!;
        Assert.Equal((null, true), (d.Summary.PublishedVersion, d.Summary.HasDraft));

        var again = await t.ImportAsync(package, User);                                // the draft already is as the package: nothing to do
        Assert.Equal((0, 0, 1), (again.Value!.Created, again.Value.Updated, again.Value.Unchanged));
        var other = package with { Items = [package.Items[0] with { TitleJson = """{"en":"Other","fa":"دیگر"}""" }] };
        Assert.Contains((await t.ImportAsync(other, User)).Errors!, e => e.Code == "draft-exists");   // another open draft is not overwritten
    }

    [Fact]
    public async Task Import_refuses_a_changed_payload_an_unknown_kind_and_an_invalid_definition_in_one_go()
    {
        var w = new DefinitionTestWorld();
        var id = await CreatePublishedFormAsync(w);
        var (s, _, db) = w.NewService();
        var item = (await s.ExportAsync(id, null)).Value!.Items[0];
        var package = new DefinitionPackage(DefinitionPackage.CurrentFormat, DateTime.UtcNow, new[]
        {
            item with { Key = "other.one", PayloadJson = item.PayloadJson.Replace("Item", "Changed") },    // hash no longer matches
            item with { Key = "other.two", Kind = "nope" },
        });
        var r = await new DefinitionTestWorld().NewService().Service.ImportAsync(package, User);
        Assert.Contains(r.Errors!, e => e.Pointer == "/items/0/contentHash" && e.Code == "hash-mismatch");
        Assert.Contains(r.Errors!, e => e.Pointer == "/items/1/kind");
        var empty = await s.ImportAsync(new DefinitionPackage("other/9", DateTime.UtcNow, Array.Empty<DefinitionPackageItem>()), User);
        Assert.Contains(empty.Errors!, e => e.Code == "unsupported-format");
        Assert.Contains(empty.Errors!, e => e.Code == "empty");
    }

    [Fact]
    public async Task Export_of_an_unpublished_definition_is_a_conflict_and_a_missing_version_is_not_found()
    {
        var (s, _, _) = new DefinitionTestWorld().NewService();
        var id = (await s.CreateAsync(DefinitionTestWorld.CreateForm(), User)).Value!.Summary.Id;
        Assert.Equal("not-published", (await s.ExportAsync(id, null)).Code);
        Assert.Equal(DefinitionFailure.NotFound, (await s.ExportAsync(id, 7)).Failure);
        Assert.True((await s.ExportAsync(id, 1)).Success);
    }

    [Fact]
    public async Task List_filters_sorts_and_pages()
    {
        var w = new DefinitionTestWorld();
        var (s, _, _) = w.NewService();
        for (var i = 0; i < 5; i++) await s.CreateAsync(DefinitionTestWorld.CreateForm($"items.f{i}"), User);
        await s.CreateAsync(new CreateDefinition("page", "p.x", "core", "\"P\"", null, "{}", null), User);
        var all = await s.ListAsync(new DefinitionListQuery(null, null, null, null, Array.Empty<(string, bool)>(), 1, 25), default);
        Assert.Equal(6, all.Total);
        var forms = await s.ListAsync(new DefinitionListQuery("form", null, null, null, new[] { ("key", true) }, 1, 2), default);
        Assert.Equal((5, 2, "items.f4"), (forms.Total, forms.Items.Count, forms.Items[0].Key));
        Assert.Equal(0, (await s.ListAsync(new DefinitionListQuery(null, null, null, true, Array.Empty<(string, bool)>(), 1, 25), default)).Total);
    }

    [Fact]
    public async Task Update_envelope_changes_the_title_with_the_revision()
    {
        var (s, _, _) = new DefinitionTestWorld().NewService();
        var d = (await s.CreateAsync(DefinitionTestWorld.CreateForm(), User)).Value!;
        var r = await s.UpdateEnvelopeAsync(d.Summary.Id, """{"en":"New"}""", null, d.Summary.Revision, User);
        Assert.Equal("""{"en":"New"}""", r.Value!.Summary.TitleJson);
        Assert.Equal(DefinitionFailure.Concurrency, (await s.UpdateEnvelopeAsync(d.Summary.Id, "\"x\"", null, d.Summary.Revision, User)).Failure);
        Assert.Equal(DefinitionFailure.Invalid, (await s.UpdateEnvelopeAsync(d.Summary.Id, "{bad", null, r.Value.Summary.Revision, User)).Failure);
    }

    // ---- SCRUM-1315: the four kinds stored, the old rows archived ----

    private const string ScreenTitle = """{"en":"Items","fa":"موارد"}""";

    /// <summary>A screen container (no head) holding the form items.new with <paramref name="form"/> as its payload.</summary>
    private static string ItemsScreen(string form) => new System.Text.Json.Nodes.JsonObject
    {
        ["forms"] = new System.Text.Json.Nodes.JsonObject
        {
            ["items.new"] = new System.Text.Json.Nodes.JsonObject
            {
                ["version"] = 1, ["title"] = System.Text.Json.Nodes.JsonNode.Parse("""{"en":"Item form","fa":"فرم مورد"}"""), ["payload"] = System.Text.Json.Nodes.JsonNode.Parse(form),
            },
        },
    }.ToJsonString();

    private static readonly string HeldForm = DefinitionTestWorld.Form.Replace("\"en\":\"Item\"", "\"en\":\"Item held\"", StringComparison.Ordinal);

    [Fact]
    public async Task SCRUM_1315_start_up_stores_the_container_and_archives_the_old_row_it_holds_once_deleting_nothing()
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = w.NewService();
        // a database of before the move: the form shipped as an old row
        Assert.True((await s.ShipAsync([new ShippedDefinition("form", "items.new", "core", """{"en":"Item form","fa":"فرم مورد"}""", null, DefinitionTestWorld.Form)], "system")).Ok);

        // the start-up: the container ships as one row of its own kind, then the old row it holds is archived
        var shipped = await s.ShipAsync([new ShippedDefinition("screen", "items.screen", "core", ScreenTitle, null, ItemsScreen(HeldForm))], "system");
        Assert.True(shipped.Ok, string.Join("; ", shipped.Problems));
        var versionsBefore = await db.DefinitionVersions.CountAsync();
        Assert.Equal(1, await s.ArchiveHeldAsync("system"));
        Assert.Equal(0, await s.ArchiveHeldAsync("system"));   // idempotent: an archived row is not published any more

        using var check = w.NewContext();
        Assert.Equal(versionsBefore, await check.DefinitionVersions.CountAsync());   // nothing deleted
        var old = await check.Definitions.Include(d => d.Versions).SingleAsync(d => d.Kind == "form" && d.Key == "items.new");
        Assert.Null(old.PublishedVersionId);
        Assert.Equal(DefinitionStatus.Retired, Assert.Single(old.Versions).Status);   // kept, no longer served
        var container = await check.Definitions.Include(d => d.PublishedVersion).SingleAsync(d => d.Kind == "screen" && d.Key == "items.screen");
        Assert.Contains("\"forms\"", container.PublishedVersion!.PayloadJson);

        // the old key resolves from the container; the container is never served as itself
        var (_, reader, _) = w.NewService();
        Assert.Contains("Item held", (await reader.GetPublishedAsync("form", "items.new"))!.PayloadJson);
        Assert.Contains(await reader.ListPublishedAsync("form"), d => d.Key == "items.new" && d.PayloadJson.Contains("Item held", StringComparison.Ordinal));
        Assert.Null(await reader.GetPublishedAsync("screen", "items.screen"));
    }

    [Fact]
    public async Task SCRUM_1315_an_edit_of_an_archived_old_key_opens_from_the_container_and_is_published_into_it()
    {
        var w = new DefinitionTestWorld();
        var (s, _, _) = w.NewService();
        Assert.True((await s.ShipAsync([new ShippedDefinition("form", "items.new", "core", """{"en":"Item form","fa":"فرم مورد"}""", null, DefinitionTestWorld.Form)], "system")).Ok);
        Assert.True((await s.ShipAsync([new ShippedDefinition("screen", "items.screen", "core", ScreenTitle, null, ItemsScreen(HeldForm))], "system")).Ok);
        await s.ArchiveHeldAsync("system");

        var (editor, _, db) = w.NewService();
        var id = (await db.Definitions.SingleAsync(d => d.Kind == "form" && d.Key == "items.new")).DefinitionId;
        var detail = await editor.GetAsync(id);
        var draft = await editor.CreateDraftAsync(id, null, detail.Value!.Summary.Revision, User);
        Assert.True(draft.Success, draft.Code);
        Assert.Contains("Item held", draft.Value!.PayloadJson);   // what the container holds now, not the archived version
        var saved = await editor.SaveDraftAsync(id, draft.Value.PayloadJson.Replace("Item held", "Item edited", StringComparison.Ordinal), "edit", draft.Value.Info.Revision, User);
        var published = await editor.PublishAsync(id, saved.Value!.Info.Revision, User);
        Assert.True(published.Success, string.Join("; ", published.Errors?.Select(e => e.Pointer + " " + e.Message) ?? []));

        var (_, reader, check) = w.NewService();
        Assert.Contains("Item edited", (await reader.GetPublishedAsync("form", "items.new"))!.PayloadJson);
        var container = await check.Definitions.Include(d => d.PublishedVersion).SingleAsync(d => d.Kind == "screen" && d.Key == "items.screen");
        Assert.Contains("Item edited", container.PublishedVersion!.PayloadJson);
        Assert.Equal(2, container.PublishedVersion.VersionNumber);
    }

    [Fact]
    public async Task SCRUM_1379_an_old_key_is_published_into_a_container_of_its_own_kind()
    {
        var w = new DefinitionTestWorld();
        var container = HeldMemberWorld.Model();
        container["model"]!["origin"]!["kind"] = "model";
        ShippedDefinition Shipped(string key, string payload) => new("model", key, "core", ScreenTitle, null, payload);
        Assert.True((await WithScreens(w, "model").Service.ShipAsync([Shipped("desk-item", """{"titleField":"name","fields":[]}""")], "system")).Ok);
        Assert.True((await WithScreens(w, "model").Service.ShipAsync([Shipped("desk.item", container.ToJsonString())], "system")).Ok);
        await WithScreens(w, "model").Service.ArchiveHeldAsync("system");

        var (editor, _, db) = WithScreens(w, "model");
        var old = await db.Definitions.SingleAsync(d => d.Kind == "model" && d.Key == "desk-item");
        var draft = await editor.CreateDraftAsync(old.DefinitionId, null, old.Revision, User);
        Assert.True(draft.Success, draft.Code);
        var saved = await editor.SaveDraftAsync(old.DefinitionId, draft.Value!.PayloadJson.Replace("\"Name\"", "\"Label\"", StringComparison.Ordinal), "edit", draft.Value.Info.Revision, User);
        var published = await editor.PublishAsync(old.DefinitionId, saved.Value!.Info.Revision, User);

        Assert.True(published.Success, published.Code);   // the stamp of the kind is raised once, though two rows of it are published
        var row = await w.NewContext().Definitions.Include(d => d.PublishedVersion).SingleAsync(d => d.Kind == "model" && d.Key == "desk.item");
        Assert.Contains("\"Label\"", row.PublishedVersion!.PayloadJson);
    }

    // ---- SCRUM-1316: customization per member ----

    /// <summary>Any payload is valid: stands for the screen kind, whose own check is not under test here.</summary>
    private sealed class AnyKind(string key) : IDefinitionKind
    {
        public string Key => key;
        public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits) => [];
        public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
    }

    /// <summary>The real service and store over the world's database, with a screen kind (a same-key screen row is its own container).</summary>
    private static (PEMS.Persistence.Services.DefinitionService Service, PEMS.Persistence.Services.DefinitionStore Store, PEMS.Persistence.Context.PEMSDbContext Db) WithScreens(DefinitionTestWorld w, string kind = "screen")
    {
        var db = w.NewContext();
        var store = new PEMS.Persistence.Services.DefinitionStore(db, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        return (new PEMS.Persistence.Services.DefinitionService(db, new IDefinitionKind[] { new PEMS.Web.Definitions.FormDefinitionKind(), new AnyKind(kind) }, w.Limits, store), store, db);
    }

    private static string FormTitled(string en) => DefinitionTestWorld.Form.Replace("\"en\":\"Item\"", $"\"en\":\"{en}\"", StringComparison.Ordinal);

    private static System.Text.Json.Nodes.JsonObject Member(string form) => new()
    {
        ["version"] = 1, ["title"] = System.Text.Json.Nodes.JsonNode.Parse("""{"en":"Item form","fa":"فرم مورد"}"""), ["payload"] = System.Text.Json.Nodes.JsonNode.Parse(form),
    };

    /// <summary>A screen container (no head) holding the forms items.new and items.edit.</summary>
    private static string TwoForms(string newForm, string editForm) => new System.Text.Json.Nodes.JsonObject
    {
        ["forms"] = new System.Text.Json.Nodes.JsonObject { ["items.new"] = Member(newForm), ["items.edit"] = Member(editForm) },
    }.ToJsonString();

    private static ShippedDefinition Screen(string key, string payload) => new("screen", key, "core", ScreenTitle, null, payload);

    private static string OneForm(string key, string form) => new System.Text.Json.Nodes.JsonObject { ["forms"] = new System.Text.Json.Nodes.JsonObject { [key] = Member(form) } }.ToJsonString();

    [Fact]
    public async Task SCRUM_1318_a_container_no_longer_shipped_is_archived_once_others_serve_all_it_holds()
    {
        var w = new DefinitionTestWorld();
        var (s, _, _) = WithScreens(w);
        // the version before shipped one shared screen; the new one ships its two forms in two containers (the keys sort before the shared one, as the module containers do)
        Assert.True((await s.ShipAsync([Screen("items.shared", TwoForms(FormTitled("New old"), FormTitled("Edit old")))], "system")).Ok);
        IReadOnlyList<ShippedDefinition> package = [Screen("items.a", OneForm("items.new", FormTitled("New now"))), Screen("items.b", OneForm("items.edit", FormTitled("Edit now")))];
        Assert.True((await s.ShipAsync(package, "system")).Ok);

        var (start, _, db) = WithScreens(w);
        var versions = await db.DefinitionVersions.CountAsync();
        Assert.Equal(0, await start.ArchiveUnshippedAsync([]));   // no package: nothing is said about what no longer ships
        var kept = new List<string>();
        Assert.Equal(1, await start.ArchiveUnshippedAsync(package, default, kept));
        Assert.Equal(0, await start.ArchiveUnshippedAsync(package, default, kept));   // idempotent
        Assert.Empty(kept);

        var (_, reader, check) = WithScreens(w);
        Assert.Equal(versions, await check.DefinitionVersions.CountAsync());   // nothing deleted
        var shared = await check.Definitions.Include(d => d.Versions).SingleAsync(d => d.Key == "items.shared");
        Assert.Null(shared.PublishedVersionId);
        Assert.Equal(DefinitionStatus.Retired, Assert.Single(shared.Versions).Status);
        Assert.Equal(2, await check.Definitions.CountAsync(d => d.Kind == "screen" && d.PublishedVersionId != null));   // what ships stays
        Assert.Contains("New now", (await reader.GetPublishedAsync("form", "items.new"))!.PayloadJson);
        Assert.Contains("Edit now", (await reader.GetPublishedAsync("form", "items.edit"))!.PayloadJson);
    }

    [Theory]
    [InlineData("serves")]       // it still serves items.edit, which no other container holds
    [InlineData("customized")]
    [InlineData("customer")]
    [InlineData("draft")]        // somebody is working on it
    public async Task SCRUM_1318_a_container_no_longer_shipped_stays_while_it_serves_something_or_is_not_the_products_own(string why)
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = WithScreens(w);
        Assert.True((await s.ShipAsync([Screen("items.shared", TwoForms(FormTitled("New old"), FormTitled("Edit old")))], "system")).Ok);
        IReadOnlyList<ShippedDefinition> package = why == "serves"
            ? [Screen("items.a", OneForm("items.new", FormTitled("New now")))]
            : [Screen("items.a", TwoForms(FormTitled("New now"), FormTitled("Edit now")))];
        Assert.True((await s.ShipAsync(package, "system")).Ok);
        db.ChangeTracker.Clear();
        var row = await db.Definitions.SingleAsync(d => d.Key == "items.shared");
        if (why == "draft") Assert.NotNull((await WithScreens(w).Service.CreateDraftAsync(row.DefinitionId, null, row.Revision, User)).Value);
        if (why == "customized") row.IsCustomized = true;
        if (why == "customer") row.Origin = DefinitionOrigin.Customer;
        if (why != "draft") await db.SaveChangesAsync();

        var kept = new List<string>();
        Assert.Equal(0, await WithScreens(w).Service.ArchiveUnshippedAsync(package, default, kept));
        string[] named = why == "customer" ? [] : ["screen items.shared"];   // a customer's own container is no business of the package
        Assert.Equal(named, kept);
        var (_, reader, check) = WithScreens(w);
        Assert.NotNull((await check.Definitions.SingleAsync(d => d.Key == "items.shared")).PublishedVersionId);
        Assert.NotNull(await reader.GetPublishedAsync("form", "items.edit"));
    }

    /// <summary>A screen container with a head that says which old screens it replaces, holding one form.</summary>
    private static string Replacing(string form, params string[] replaces) => new System.Text.Json.Nodes.JsonObject
    {
        ["screen"] = new System.Text.Json.Nodes.JsonObject { ["module"] = "items", ["slug"] = "new-one", ["replaces"] = new System.Text.Json.Nodes.JsonArray(replaces.Select(r => (System.Text.Json.Nodes.JsonNode?)r).ToArray()) },
        ["forms"] = new System.Text.Json.Nodes.JsonObject { ["items.new-one"] = Member(form) },
    }.ToJsonString();

    [Theory]
    [InlineData("untouched")]
    [InlineData("customized")]
    public async Task SCRUM_1250_a_screen_that_replaces_an_old_one_archives_it_even_while_it_still_serves_a_definition(string why)
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = WithScreens(w);
        // the old screen of an earlier version, which still serves the form items.old (no other container holds it: the case ArchiveUnshipped keeps published)
        Assert.True((await s.ShipAsync([Screen("items.old-one", OneForm("items.old", FormTitled("Old")))], "system")).Ok);
        if (why == "customized") { var row = await db.Definitions.SingleAsync(d => d.Key == "items.old-one"); row.IsCustomized = true; await db.SaveChangesAsync(); }
        IReadOnlyList<ShippedDefinition> package = [Screen("items.new-one", Replacing(FormTitled("New"), "old-one", "other.gone"))];
        Assert.True((await s.ShipAsync(package, "system")).Ok);

        var (start, _, _) = WithScreens(w);
        Assert.Equal(0, await start.ArchiveReplacedAsync([]));          // no package: nothing is said
        var told = new List<string>();
        Assert.Equal(1, await start.ArchiveReplacedAsync(package, default, told));
        Assert.Equal(0, await start.ArchiveReplacedAsync(package, default, told));   // idempotent
        Assert.Equal(why == "customized" ? ["screen items.old-one"] : [], told);

        var (_, reader, check) = WithScreens(w);
        var old = await check.Definitions.Include(d => d.Versions).SingleAsync(d => d.Key == "items.old-one");
        Assert.Null(old.PublishedVersionId);
        Assert.Equal(DefinitionStatus.Retired, Assert.Single(old.Versions).Status);   // kept in the history, nothing deleted
        Assert.NotNull((await check.Definitions.SingleAsync(d => d.Key == "items.new-one")).PublishedVersionId);   // the replacing screen stays
        Assert.Null(await reader.GetPublishedAsync("form", "items.old"));
        Assert.NotNull(await reader.GetPublishedAsync("form", "items.new-one"));
    }

    [Fact]
    public void SCRUM_1250_replaced_names_the_screen_containers_and_pages_of_the_old_slugs_and_never_the_screen_itself()
    {
        var payload = System.Text.Json.Nodes.JsonNode.Parse("""{ "screen": { "module": "core", "slug": "x", "replaces": ["a", "vdr.b", "x", " "] } }""")!.AsObject();
        Assert.Equal([("screen", "core.a"), ("page", "a"), ("screen", "vdr.b"), ("page", "b")], DefinitionSections.Replaced("screen", "core.x", payload));
        Assert.Empty(DefinitionSections.Replaced("model", "core.x", payload));   // only a screen may replace
        Assert.Empty(DefinitionSections.Replaced("screen", "core.x", System.Text.Json.Nodes.JsonNode.Parse("""{ "screen": { "module": "core" } }""")!.AsObject()));
    }

    [Fact]
    public async Task SCRUM_1316_a_product_upgrade_of_a_customized_container_upgrades_every_member_the_customer_did_not_change()
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = WithScreens(w);
        Assert.True((await s.ShipAsync([new ShippedDefinition("screen", "items.screen", "core", ScreenTitle, null, TwoForms(FormTitled("New v1"), FormTitled("Edit v1")))], "system")).Ok);

        // the customer changes one member (items.new) of the container
        var id = (await db.Definitions.SingleAsync(d => d.Kind == "screen" && d.Key == "items.screen")).DefinitionId;
        var (editor, _, _) = WithScreens(w);
        var detail = await editor.GetAsync(id);
        var draft = await editor.CreateDraftAsync(id, null, detail.Value!.Summary.Revision, User);
        var saved = await editor.SaveDraftAsync(id, draft.Value!.PayloadJson.Replace("New v1", "New mine", StringComparison.Ordinal), "mine", draft.Value.Info.Revision, User);
        Assert.True((await editor.PublishAsync(id, saved.Value!.Info.Revision, User)).Success);

        // the product ships a new version of both members: the customer's member stays, the other one is upgraded
        var (shipper, _, _) = WithScreens(w);
        var result = await shipper.ShipAsync([new ShippedDefinition("screen", "items.screen", "core", ScreenTitle, null, TwoForms(FormTitled("New v2"), FormTitled("Edit v2")))], "system");
        Assert.True(result.Ok, string.Join("; ", result.Problems));
        Assert.Equal(new[] { "screen items.screen: form items.new" }, result.KeptMembers);

        var (_, reader, check) = WithScreens(w);
        Assert.Contains("New mine", (await reader.GetPublishedAsync("form", "items.new"))!.PayloadJson);
        Assert.Contains("Edit v2", (await reader.GetPublishedAsync("form", "items.edit"))!.PayloadJson);
        var row = await check.Definitions.SingleAsync(d => d.Kind == "screen" && d.Key == "items.screen");
        Assert.True(row.IsCustomized);   // one member is still the customer's

        // a second run of the same package changes nothing
        var (again, _, _) = WithScreens(w);
        var rerun = await again.ShipAsync([new ShippedDefinition("screen", "items.screen", "core", ScreenTitle, null, TwoForms(FormTitled("New v2"), FormTitled("Edit v2")))], "system");
        Assert.Equal((1, 0), (rerun.Unchanged, rerun.KeptMembers?.Count ?? 0));
    }

    /// <summary>A same-key screen container: its head is the old screen m.s (purpose <paramref name="purpose"/>), and it holds the form items.new.</summary>
    private static string SameKeyScreen(string purpose) => new System.Text.Json.Nodes.JsonObject
    {
        ["screen"] = new System.Text.Json.Nodes.JsonObject
        {
            ["module"] = "m", ["slug"] = "s", ["purpose"] = purpose,
            ["origin"] = new System.Text.Json.Nodes.JsonObject { ["kind"] = "screen", ["key"] = "m.s", ["props"] = new System.Text.Json.Nodes.JsonArray("purpose") },
        },
        ["forms"] = new System.Text.Json.Nodes.JsonObject { ["items.new"] = Member(FormTitled("Held")) },
    }.ToJsonString();

    [Fact]
    public async Task SCRUM_1316_a_same_key_row_customized_before_the_move_keeps_its_head_and_serves_its_members_from_the_container()
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = WithScreens(w);
        // before the move: the old screen m.s shipped flat, then customized
        Assert.True((await s.ShipAsync([new ShippedDefinition("screen", "m.s", "core", ScreenTitle, null, """{"purpose":"list"}""")], "system")).Ok);
        var id = (await db.Definitions.SingleAsync(d => d.Kind == "screen" && d.Key == "m.s")).DefinitionId;
        var (editor, _, _) = WithScreens(w);
        var draft = await editor.CreateDraftAsync(id, null, (await editor.GetAsync(id)).Value!.Summary.Revision, User);
        var saved = await editor.SaveDraftAsync(id, """{"purpose":"mine"}""", "mine", draft.Value!.Info.Revision, User);
        Assert.True((await editor.PublishAsync(id, saved.Value!.Info.Revision, User)).Success);

        // the move ships the same key as a container: the customer's flat screen becomes its head, its member is served from it
        var (shipper, _, _) = WithScreens(w);
        var result = await shipper.ShipAsync([new ShippedDefinition("screen", "m.s", "core", ScreenTitle, null, SameKeyScreen("list"))], "system");
        Assert.True(result.Ok, string.Join("; ", result.Problems));
        Assert.Equal(new[] { "screen m.s: screen m.s" }, result.KeptMembers);
        var (_, reader, _) = WithScreens(w);
        Assert.Contains("Held", (await reader.GetPublishedAsync("form", "items.new"))!.PayloadJson);
        Assert.Contains("mine", (await reader.GetPublishedAsync("screen", "m.s"))!.PayloadJson);

        // a rollback to the flat version of before the move goes into the head too: the member is still served
        var (roller, _, check) = WithScreens(w);
        var row = await check.Definitions.SingleAsync(d => d.DefinitionId == id);
        var rolled = await roller.RollbackAsync(id, 1, row.Revision, User);
        Assert.True(rolled.Success, rolled.Code);
        var (_, after, _) = WithScreens(w);
        Assert.Contains("\"list\"", (await after.GetPublishedAsync("screen", "m.s"))!.PayloadJson);
        Assert.Contains("Held", (await after.GetPublishedAsync("form", "items.new"))!.PayloadJson);
    }

    [Fact]
    public async Task SCRUM_1316_the_impact_check_reads_a_container_member_by_member()
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = w.NewService();
        var withOptions = DefinitionTestWorld.Form.Replace("""{"name":"tag","label":{"en":"Tag","fa":"تگ"}}""",
            """{"name":"tag","label":{"en":"Tag","fa":"تگ"}},{"name":"dept","label":{"en":"Department","fa":"واحد"},"kind":"select","optionsFrom":"items-src"}""", StringComparison.Ordinal);
        var shipped = await s.ShipAsync([new ShippedDefinition("screen", "items.screen", "core", ScreenTitle, null, TwoForms(withOptions, FormTitled("Edit")))], "system");
        Assert.True(shipped.Ok, string.Join("; ", shipped.Problems));
        var kinds = new IDefinitionKind[] { new PEMS.Web.Definitions.FormDefinitionKind() };

        // the user of the data source is the form inside the container, by its old kind and key (not the container)
        var impact = new PEMS.Persistence.Services.DefinitionImpactService(w.NewContext(), kinds);
        Assert.Equal(new[] { new DefinitionUsage("form", "items.new", "options") }, await impact.UsedByAsync("data-source", "items-src"));
        var id = (await db.Definitions.SingleAsync(d => d.Kind == "screen" && d.Key == "items.screen")).DefinitionId;
        Assert.Contains(await impact.ReferencesAsync(id), t => t.Kind == "data-source" && t.Key == "items-src" && t.Role == "options");

        // a draft of the container that drops a field of one member is blocked at that member's place
        var draft = await s.CreateDraftAsync(id, null, (await s.GetAsync(id)).Value!.Summary.Revision, User);
        var editWithout = FormTitled("Edit").Replace("""{"name":"tag","label":{"en":"Tag","fa":"تگ"}}""", """{"name":"other","label":{"en":"Other","fa":"دیگر"}}""", StringComparison.Ordinal);
        Assert.True((await s.SaveDraftAsync(id, TwoForms(withOptions, editWithout), "drop", draft.Value!.Info.Revision, User)).Success);
        var report = await new PEMS.Persistence.Services.DefinitionImpactService(w.NewContext(), kinds).PrecheckPublishAsync(id);
        Assert.True(report.Blocked);
        Assert.Contains(report.Items, i => i.Severity == "blocked" && i.Path == "/forms/items.edit/payload/fields/tag");
        Assert.DoesNotContain(report.Items, i => i.Path.StartsWith("/forms/items.new/", StringComparison.Ordinal) && i.Severity == "blocked");
    }

    // ---- SCRUM-1317: the editor, the shipped difference and the ownership preflight read a container member by member ----

    private static string FormWith(params string[] fields)
        => DefinitionTestWorld.Form.Replace("""[{"name":"tag","label":{"en":"Tag","fa":"تگ"}}]""", "[" + string.Join(",", fields) + "]", StringComparison.Ordinal);

    private static string FieldOf(string name, string kind, bool platform)
        => $$"""{"name":"{{name}}","label":{"en":"{{name}}","fa":"{{name}}"},"kind":"{{kind}}"{{(platform ? ",\"owner\":\"platform\"" : "")}}}""";

    private static ShippedDefinition ItemsPackage(string newForm, string editForm) => new("screen", "items.screen", "core", ScreenTitle, null, TwoForms(newForm, editForm));

    /// <summary>The customer publishes <paramref name="payload"/> as the container items.screen.</summary>
    private static async Task CustomizeItemsAsync(DefinitionTestWorld w, string payload)
    {
        var (editor, _, db) = WithScreens(w);
        var id = (await db.Definitions.AsNoTracking().SingleAsync(d => d.Kind == "screen" && d.Key == "items.screen")).DefinitionId;
        var draft = await editor.CreateDraftAsync(id, null, (await editor.GetAsync(id)).Value!.Summary.Revision, User);
        var saved = await editor.SaveDraftAsync(id, payload, "mine", draft.Value!.Info.Revision, User);
        Assert.True((await editor.PublishAsync(id, saved.Value!.Info.Revision, User)).Success);
    }

    private static PEMS.Persistence.Services.DefinitionImpactService ImpactOf(DefinitionTestWorld w)
        => new(w.NewContext(), new IDefinitionKind[] { new PEMS.Web.Definitions.FormDefinitionKind(), new AnyKind("screen") });

    [Fact]
    public async Task SCRUM_767_a_publish_that_added_a_form_to_a_container_can_be_rolled_back_but_a_draft_may_not_take_a_form_out()
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = WithScreens(w);
        Assert.True((await s.ShipAsync([Screen("items.screen", OneForm("items.new", FormTitled("New")))], "system")).Ok);
        await CustomizeItemsAsync(w, TwoForms(FormTitled("New"), FormTitled("Edit")));   // version 2 adds items.edit
        var id = (await db.Definitions.AsNoTracking().SingleAsync(d => d.Kind == "screen" && d.Key == "items.screen")).DefinitionId;

        var back = await ImpactOf(w).PrecheckRollbackAsync(id, 1);
        Assert.False(back.Blocked, back.Text());
        var told = Assert.Single(back.Items, i => i.Severity == "warning");
        Assert.Equal("/forms/items.edit", told.Path);
        Assert.Contains("items.edit", told.MessageFa!, StringComparison.Ordinal);

        var (editor, _, _) = WithScreens(w);
        var draft = await editor.CreateDraftAsync(id, null, (await editor.GetAsync(id)).Value!.Summary.Revision, User);
        await editor.SaveDraftAsync(id, OneForm("items.new", FormTitled("New")), "out", draft.Value!.Info.Revision, User);
        var publish = await ImpactOf(w).PrecheckPublishAsync(id);
        Assert.Contains(publish.Items, i => i.Severity == "blocked" && i.Path == "/forms/items.edit");

        var (fresh, _, _) = WithScreens(w);
        var rolled = await fresh.RollbackAsync(id, 1, (await fresh.GetAsync(id)).Value!.Summary.Revision, User);
        Assert.True(rolled.Success, rolled.Code);
        Assert.Null(await WithScreens(w).Store.GetPublishedAsync("form", "items.edit"));
    }

    [Fact]
    public async Task SCRUM_767_an_old_key_draft_cannot_change_the_platform_fields_of_the_form_its_container_ships()
    {
        var w = new DefinitionTestWorld();
        var code = FieldOf("code", "text", platform: true);
        var note = FieldOf("note", "text", platform: false);
        var (s, _, db) = w.NewService();
        Assert.True((await s.CreateAsync(DefinitionTestWorld.CreateForm("items.new", FormWith(code, note)), User)).Success);   // a customer's own row of the key, published before the move
        var row = (await db.Definitions.AsNoTracking().SingleAsync(d => d.Kind == "form")).DefinitionId;
        Assert.True((await s.PublishAsync(row, (await s.GetDraftAsync(row)).Value!.Info.Revision, User)).Success);
        Assert.True((await WithScreens(w).Service.ShipAsync([Screen("items.screen", OneForm("items.new", FormWith(code, note)))], "system")).Ok);

        async Task<DefinitionOutcome<DefinitionDetail>> PublishAsync(string form)
        {
            var (editor, _, _) = WithScreens(w);
            if (!(await editor.GetDraftAsync(row)).Success) Assert.True((await editor.CreateDraftAsync(row, null, (await editor.GetAsync(row)).Value!.Summary.Revision, User)).Success);
            var saved = await editor.SaveDraftAsync(row, form, "edit", (await editor.GetDraftAsync(row)).Value!.Info.Revision, User);
            Assert.True(saved.Success, saved.Code);
            var check = await editor.CheckDraftAsync(row);
            var done = await editor.PublishAsync(row, saved.Value!.Info.Revision, User);
            Assert.Equal(done.Success, check.Success);
            if (!done.Success) Assert.Equal(done.Errors!, check.Errors!);
            return done;
        }

        var refused = await PublishAsync(FormWith(note));
        Assert.Contains(refused.Errors!, e => e.Code == "platform-field-removed");
        Assert.True((await PublishAsync(FormWith(code, note.Replace("\"en\":\"note\"", "\"en\":\"My note\"", StringComparison.Ordinal)))).Success);
    }

    private sealed class FirstFieldCheck : IDefinitionKeyedCheck
    {
        public string Kind => "form";
        public Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<DefinitionFieldError>>(key == "items.edit" ? [new("/fields/0", "keyed", "Def_Err_Keyed", appKey + " " + key)] : []);
    }

    [Fact]
    public async Task SCRUM_1317_the_editor_checks_a_container_as_the_store_does()
    {
        var w = new DefinitionTestWorld();
        var (s, _, db) = WithScreens(w);
        Assert.True((await s.ShipAsync([ItemsPackage(FormTitled("New"), FormTitled("Edit"))], "system")).Ok);
        var services = new ServiceCollection().AddSingleton<IDefinitionKind>(new PEMS.Web.Definitions.FormDefinitionKind()).AddSingleton<IDefinitionKind>(new AnyKind("screen"))
            .AddSingleton<IDefinitionKind>(new AnyKind("workflow")).AddSingleton<IDefinitionKeyedCheck>(new FirstFieldCheck()).BuildServiceProvider();
        IReadOnlyList<DefinitionFieldError> Problems(string kind, string payload) => PEMS.Web.Definitions.DefinitionEditorProblems.Of(services, kind, payload);

        Assert.Empty(Problems("screen", TwoForms(FormTitled("New"), FormTitled("Edit"))));
        Assert.Empty(Problems("flow", """{"flow":{"module":"m","slug":"s","name":"N"}}"""));   // a flow has no kind of its own: what it holds is checked by its old kind

        // a member that is not valid is found at its place, the same finding the store answers on validate
        var broken = TwoForms(FormTitled("New"), FormWith(FieldOf("tag", "text", platform: false), FieldOf("tag", "text", platform: false)));   // one name twice
        var found = Problems("screen", broken);
        Assert.Contains(found, p => p.Pointer == "/forms/items.edit/payload/fields/1/name" && p.Code == "duplicate");
        var id = (await db.Definitions.AsNoTracking().SingleAsync(d => d.Kind == "screen" && d.Key == "items.screen")).DefinitionId;
        var draft = await s.CreateDraftAsync(id, null, (await s.GetAsync(id)).Value!.Summary.Revision, User);
        var saved = await s.SaveDraftAsync(id, broken, "broken", draft.Value!.Info.Revision, User);
        var refused = await s.ValidateAsync(id, saved.Value!.Info.Revision, User);
        Assert.Equal(DefinitionFailure.Invalid, refused.Failure);
        Assert.Equal(refused.Errors!.Select(e => (e.Pointer, e.Code)).Order(), found.Select(e => (e.Pointer, e.Code)).Order());

        // the checks that need a key are asked for each definition the container gives, under its old key
        var summary = (await s.GetAsync(id)).Value!.Summary;
        var keyed = Assert.Single(await PEMS.Web.Definitions.DefinitionEditorProblems.OfAsync(services, summary, TwoForms(FormTitled("New"), FormTitled("Edit")), CancellationToken.None));
        Assert.Equal(("/forms/items.edit/payload/fields/0", "core items.edit"), (keyed.Pointer, keyed.Message));
    }

    [Fact]
    public async Task SCRUM_1317_the_difference_from_shipped_of_a_held_member_is_the_one_inside_its_container()
    {
        var w = new DefinitionTestWorld();
        var (s, _, _) = WithScreens(w);
        Assert.True((await s.ShipAsync([new ShippedDefinition("form", "items.new", "core", ScreenTitle, null, FormTitled("Old row"))], "system")).Ok);   // the row of before the move
        Assert.True((await s.ShipAsync([ItemsPackage(FormTitled("New v1"), FormTitled("Edit v1"))], "system")).Ok);
        Assert.Equal(1, await s.ArchiveHeldAsync("system"));
        async Task<List<Dictionary<string, object?>>> Rows(string key)
        {
            var services = new ServiceCollection().AddSingleton<IDefinitionService>(WithScreens(w).Service).BuildServiceProvider();
            var provider = new PEMS.Web.Definitions.DefinitionUpstreamGridProvider(services.GetRequiredService<IServiceScopeFactory>());
            var request = new PEMS.Web.Definitions.GridDataRequest(new GridRequest(1, 50, [], [new GridFilter("ref", "eq", "core:form:" + key)], null), "en", ["SystemAdmin"], User, new Dictionary<string, string?>());
            return (await provider.QueryAsync(request, CancellationToken.None)).Items.Cast<Dictionary<string, object?>>().ToList();
        }
        Assert.Empty(await Rows("items.new"));   // as shipped

        await CustomizeItemsAsync(w, TwoForms(FormTitled("New mine"), FormTitled("Edit v1")));
        var row = Assert.Single(await Rows("items.new"));
        Assert.Equal(("/title/en", "\"New mine\"", "\"New v1\"", false), ((string)row["pointer"]!, (string)row["published"]!, (string)row["shipped"]!, (bool)row["upstreamChanged"]!));
        Assert.Equal("/p/definition-editor?ref=core%3Aform%3Aitems.new&pointer=%2Ftitle", row["openUrl"]);   // the old document's own pointer, which the editor opens by the old key
        Assert.Empty(await Rows("items.edit"));   // the other member is as shipped

        // an update of the other member only, then one of the customer's
        Assert.True((await WithScreens(w).Service.ShipAsync([ItemsPackage(FormTitled("New v1"), FormTitled("Edit v2"))], "system")).Ok);
        Assert.False((bool)Assert.Single(await Rows("items.new"))["upstreamChanged"]!);
        Assert.Empty(await Rows("items.edit"));
        Assert.True((await WithScreens(w).Service.ShipAsync([ItemsPackage(FormTitled("New v3"), FormTitled("Edit v2"))], "system")).Ok);
        row = Assert.Single(await Rows("items.new"));
        Assert.Equal(("\"New mine\"", "\"New v3\"", true), ((string)row["published"]!, (string)row["shipped"]!, (bool)row["upstreamChanged"]!));
    }

    [Fact]
    public async Task SCRUM_1317_a_platform_field_conflict_in_a_customized_form_member_stops_the_ship_before_anything_changes()
    {
        var code = FieldOf("code", "text", platform: true);
        var v1 = ItemsPackage(FormWith(code), FormWith(code));
        var w = new DefinitionTestWorld();
        Assert.True((await WithScreens(w).Service.ShipAsync([v1], "system")).Ok);
        await CustomizeItemsAsync(w, TwoForms(FormWith(code, FieldOf("status", "text", platform: false)), FormWith(code)));   // the customer's own "status" in items.new
        Assert.Empty(await WithScreens(w).Service.CheckOwnershipAsync([v1]));                                                 // the product ships nothing new
        var before = await w.NewContext().DefinitionVersions.CountAsync();

        // the update: a platform field "status" in items.new, and another type of "code" in items.edit, which the customer did not change (the product's form: no conflict)
        var v2 = ItemsPackage(FormWith(code, FieldOf("status", "number", platform: true)), FormWith(FieldOf("code", "number", platform: true)));
        var problem = Assert.Single(await WithScreens(w).Service.CheckOwnershipAsync([v2]));
        Assert.Equal(("form", "core", "items.new", "status", "name-taken"), (problem.Kind, problem.AppKey, problem.Key, problem.Field, problem.Code));
        var result = await WithScreens(w).Service.ShipAsync([v2], "system");
        Assert.False(result.Ok);
        Assert.Contains("form/core/items.new", Assert.Single(result.Problems));
        Assert.Equal(before, await w.NewContext().DefinitionVersions.CountAsync());   // nothing written

        // an update without a conflict reaches the customized member through its platform fields, as before
        var v3 = ItemsPackage(FormWith(code, FieldOf("grade", "number", platform: true)), FormWith(code));
        Assert.Empty(await WithScreens(w).Service.CheckOwnershipAsync([v3]));
        Assert.True((await WithScreens(w).Service.ShipAsync([v3], "system")).Ok);
        var merged = (await WithScreens(w).Store.GetPublishedAsync("form", "items.new"))!.PayloadJson;
        Assert.Contains("\"status\"", merged);
        Assert.Contains("\"grade\"", merged);
    }
}
