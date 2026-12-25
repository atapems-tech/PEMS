using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Tests.Definitions;

/// <summary>
/// The package path of a definition: its title and description come with it (SCRUM-1223), and what the vendor signed stays the product's when it is published (SCRUM-1273).
/// </summary>
public class PackageDraftsTests
{
    private const string User = HeldMemberWorld.User;
    private const string Desk = """{"en":"Desk","fa":"میز"}""";
    private const string Front = """{"en":"Front desk","fa":"میز جلو"}""";
    private const string About = """{"en":"The desk of the front","fa":"میز بخش جلو"}""";

    private static DefinitionPackage Package(string kind, string key, string payload, string title = Desk, string? description = null)
    {
        var canonical = Canonical(payload);
        return new(DefinitionPackage.CurrentFormat, DateTime.UtcNow, [new DefinitionPackageItem(kind, key, "core", title, description, canonical, DefinitionService.Hash(canonical), 7)]);
    }

    private static string Canonical(string payload)
    {
        return Sorted(JsonNode.Parse(payload))!.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sorted(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Sorted).ToArray()),
        _ => node?.DeepClone(),
    };

    private static string Board(string newForm = "New", string editForm = "Edit")
    {
        var screen = HeldMemberWorld.Screen();
        screen["forms"]!["board.new"] = HeldMemberWorld.Member(HeldMemberWorld.Form(newForm));
        screen["forms"]!["board.edit"] = HeldMemberWorld.Member(HeldMemberWorld.Form(editForm), "Edit form", "فرم ویرایش");
        return screen.ToJsonString();
    }

    private static async Task<Definition> RowAsync(HeldMemberWorld world, string kind, string key)
        => await world.New().Db.Definitions.AsNoTracking().Include(d => d.Versions).Include(d => d.PublishedVersion).SingleAsync(d => d.Kind == kind && d.Key == key);

    private static async Task<DefinitionImportResult> ImportAsync(HeldMemberWorld world, DefinitionPackage package, bool shipped = true)
    {
        var imported = await world.New().Definitions.ImportAsync(package, User, shipped);
        Assert.True(imported.Success, imported.Errors?.FirstOrDefault()?.Message ?? imported.Code);
        return imported.Value!;
    }

    private static async Task PublishAsync(HeldMemberWorld world, string kind, string key)
    {
        var r = world.New();
        var id = (await r.RowAsync(kind, key)).Id;
        var published = await r.Definitions.PublishAsync(id, (await r.Definitions.GetDraftAsync(id)).Value!.Info.Revision, User);
        Assert.True(published.Success, published.Errors?.FirstOrDefault()?.Message ?? published.Code);
    }

    /// <summary>The customer changes the form board.new of the shipped screen.</summary>
    private static async Task CustomizeAsync(HeldMemberWorld world)
    {
        await ImportAsync(world, Package("screen", "desk.board", Board("Mine")), shipped: false);
        await PublishAsync(world, "screen", "desk.board");
        Assert.True((await RowAsync(world, "screen", "desk.board")).IsCustomized);
    }

    [Fact]
    public async Task An_imported_title_waits_in_the_draft_and_the_publish_applies_it_and_a_rollback_brings_the_old_one_back()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        Assert.Equal(1, (await ImportAsync(world, Package("screen", "desk.board", Board(), Front, About), shipped: false)).Updated);   // the same content: only the title is new
        Assert.Equal(Desk, (await RowAsync(world, "screen", "desk.board")).TitleJson);

        await PublishAsync(world, "screen", "desk.board");
        var row = await RowAsync(world, "screen", "desk.board");
        Assert.Equal((Front, About, false), (row.TitleJson, row.DescriptionJson, row.IsCustomized));

        Assert.True((await world.New().Definitions.RollbackAsync(row.DefinitionId, 1, row.Revision, User)).Success);
        row = await RowAsync(world, "screen", "desk.board");
        Assert.Equal((Desk, null), (row.TitleJson, row.DescriptionJson));
    }

    [Fact]
    public async Task The_title_of_a_page_or_form_of_a_container_goes_into_the_container()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        await ImportAsync(world, Package("form", "board.new", HeldMemberWorld.Form("New"), Front, About));
        await PublishAsync(world, "form", "board.new");
        var entry = (await world.New().PublishedAsync("screen", "desk.board"))["forms"]!["board.new"]!;
        Assert.True(DefinitionMembers.SameJson(Front, entry["title"]!.ToJsonString()));
        Assert.True(DefinitionMembers.SameJson(About, entry["description"]!.ToJsonString()));
        Assert.Equal(Desk, (await RowAsync(world, "screen", "desk.board")).TitleJson);
        Assert.False((await RowAsync(world, "screen", "desk.board")).IsCustomized);   // the vendor's form in a screen nobody changed: the screen is still the product's
    }

    [Fact]
    public async Task A_start_ships_a_title_that_changed_alone_and_leaves_the_title_an_administrator_gave()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var renamed = HeldMemberWorld.Package().Select(p => p.Key == "desk.board" ? p with { TitleJson = Front } : p).ToList();
        Assert.Equal((1, 4), await ShippedAsync(renamed));
        Assert.Equal(Front, (await RowAsync(world, "screen", "desk.board")).TitleJson);

        var row = await RowAsync(world, "screen", "desk.board");
        Assert.True((await world.New().Definitions.UpdateEnvelopeAsync(row.DefinitionId, About, null, row.Revision, User)).Success);
        Assert.Equal((0, 5), await ShippedAsync(renamed));
        Assert.Equal(About, (await RowAsync(world, "screen", "desk.board")).TitleJson);

        async Task<(int, int)> ShippedAsync(IReadOnlyList<ShippedDefinition> package)
        {
            var done = await world.New().Definitions.ShipAsync(package, "system");
            Assert.True(done.Ok, string.Join(" | ", done.Problems));
            return (done.Upgraded, done.Unchanged);
        }
    }

    [Fact]
    public async Task A_new_definition_of_the_vendor_is_the_products_once_published_and_the_next_release_updates_it()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        const string payload = """{"layout":"list-page"}""";
        Assert.Equal(1, (await ImportAsync(world, Package("page", "desk-help", payload))).Created);
        await PublishAsync(world, "page", "desk-help");
        var row = await RowAsync(world, "page", "desk-help");
        Assert.Equal((DefinitionOrigin.System, false, row.PublishedVersionId), (row.Origin, row.IsCustomized, row.ShippedVersionId));

        Assert.Equal((0, 0, 1), Counts(await ImportAsync(world, Package("page", "desk-help", payload))));   // the same package again leaves no draft
        var release = await world.New().Definitions.ShipAsync([new ShippedDefinition("page", "desk-help", "core", Desk, null, """{"layout":"form-page"}""")], "system");
        Assert.Equal((1, 0), (release.Upgraded, release.CustomerOwned));
    }

    [Fact]
    public async Task The_same_file_without_the_signature_of_the_vendor_is_a_change_of_the_customer()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        await ImportAsync(world, Package("page", "desk-help", "{}"), shipped: false);
        await PublishAsync(world, "page", "desk-help");
        Assert.Equal((DefinitionOrigin.Customer, null), ((await RowAsync(world, "page", "desk-help")).Origin, (await RowAsync(world, "page", "desk-help")).ShippedVersionId));
    }

    [Fact]
    public async Task A_vendor_change_of_a_customized_container_is_drafted_with_the_customers_part_kept()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        await CustomizeAsync(world);
        var package = Package("screen", "desk.board", Board("New of the product", "Edit of the product"), Front);
        await ImportAsync(world, package);
        var draft = (await world.New().DraftAsync("screen", "desk.board"))!;
        Assert.Contains("Mine", draft["forms"]!["board.new"]!.ToJsonString());
        Assert.Contains("Edit of the product", draft["forms"]!["board.edit"]!.ToJsonString());
        Assert.Equal((0, 0, 1), Counts(await ImportAsync(world, package)));   // the open draft already carries it

        await PublishAsync(world, "screen", "desk.board");
        var row = await RowAsync(world, "screen", "desk.board");
        var shipped = row.Versions.Single(v => v.DefinitionVersionId == row.ShippedVersionId);
        Assert.Equal((true, Front, DefinitionStatus.Retired), (row.IsCustomized, row.TitleJson, shipped.Status));
        Assert.Contains("New of the product", shipped.PayloadJson);
        Assert.Equal((0, 0, 1), Counts(await ImportAsync(world, package)));   // nothing new from the product
    }

    [Fact]
    public async Task An_edited_vendor_draft_is_the_customers()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        await ImportAsync(world, Package("screen", "desk.board", Board("New of the product")));
        var r = world.New();
        var id = (await r.RowAsync("screen", "desk.board")).Id;
        var draft = (await r.Definitions.GetDraftAsync(id)).Value!;
        Assert.True((await r.Definitions.SaveDraftAsync(id, Board("Edited"), null, draft.Info.Revision, User)).Success);
        await PublishAsync(world, "screen", "desk.board");
        Assert.True((await RowAsync(world, "screen", "desk.board")).IsCustomized);
    }

    private static (int Created, int Updated, int Unchanged) Counts(DefinitionImportResult r) => (r.Created, r.Updated, r.Unchanged);
}
