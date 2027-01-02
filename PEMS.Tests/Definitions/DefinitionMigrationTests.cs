using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;

namespace PEMS.Tests.Definitions;

/// <summary>A change of the product's definitions as a file without code: what it may say, that a new and an updated database get the same, that it runs once, and that what an
/// installation changed stays and is listed. Synthetic definitions only.</summary>
public sealed class DefinitionMigrationTests : IDisposable
{
    private const string First = "20270301120000_task_due", Second = "20270302120000_task_name", Task = "core:model:desk.task" + ServedDefinitions.StoredMark;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("pems-migrations-");

    public DefinitionMigrationTests()
    {
        foreach (var d in HeldMemberWorld.Package().Where(d => d.Kind is "model" or "module")) Put($"System/{d.Kind}/core/{d.Key}.json", ShippedDefinitionFiles.EnvelopeOf(d).ToJsonString());
    }

    public void Dispose() => _root.Delete(recursive: true);

    private string Seeds => Path.Combine(_root.FullName, "System");

    private void Put(string file, string text)
    {
        var path = Path.Combine(_root.FullName, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string Says(string changes) => $$"""{ "title": { "en": "Tasks", "fa": "کارها" }, "back": "versions", "changes": [ {{changes}} ] }""";

    private static string Change(string at, string what) => $$"""{ "kind": "model", "key": "desk.task", "at": "{{at}}", {{what}} }""";

    private static readonly string AddDue = Says(Change("/payload/fields/due", """ "add": { "slug": "due", "type": "date" }, "after": "name" """));

    private static string Rename(string en) => Says(Change("/payload/fields/name/title/en", $$""" "change": "{{en}}" """));

    private IReadOnlyList<ShippedDefinition> Package() => ShippedDefinitionFiles.Envelopes(Seeds).Select(d => ShippedDefinitionFiles.Shipped(d.Envelope)!).ToList();

    private async Task<List<string>> StartAsync(HeldMemberWorld world)   // as the first part of an install does
    {
        var request = world.New();
        var files = DefinitionMigrations.Of(Seeds);
        var shipped = await request.Definitions.ShipAsync(await DefinitionMigrations.PackageAsync(request.Db, files, Package(), null), "system");
        Assert.True(shipped.Ok, string.Join(" | ", shipped.Problems));
        await DefinitionMigrations.RecordAsync(request.Db, files, null);
        return await world.New().Db.AppliedPackages.Where(p => p.Kind == DefinitionMigrations.Kind).OrderBy(p => p.AppliedPackageId).Select(p => p.Summary!).ToListAsync();
    }

    private static async Task<JsonArray> FieldsAsync(HeldMemberWorld world) => (JsonArray)(await world.New().PublishedAsync("model", "desk.task"))["fields"]!;

    private static async Task OwnTitleAsync(HeldMemberWorld world, string en)
    {
        var request = world.New();
        Assert.True((await request.Designer.SetTextAsync(Task, "/fields/0/title", en, "خودی", HeldMemberWorld.User)).Success);
        Assert.True((await request.Workbench.PublishAsync(Task, HeldMemberWorld.User)).Success);
    }

    [Fact]
    public async Task A_new_and_an_updated_database_get_the_same_and_each_file_is_recorded_once()
    {
        var (old, fresh) = (new HeldMemberWorld(), new HeldMemberWorld());
        Assert.Empty(await StartAsync(old));
        Put($"Migrations/{First}.json", AddDue);
        Assert.Equal([First], await StartAsync(old));
        Put($"Migrations/{Second}.json", Rename("Subject"));
        Assert.Equal([First, Second], await StartAsync(old));
        Assert.Equal([First, Second], await StartAsync(old));
        Assert.Equal([First, Second], await StartAsync(fresh));

        var fields = await FieldsAsync(old);
        Assert.Equal(["name", "due"], Slug.SlugsIn(fields));
        Assert.Equal("Subject", (string?)fields[0]!["title"]!["en"]);
        Assert.True(JsonNode.DeepEquals(fields, await FieldsAsync(fresh)));
    }

    [Fact]
    public async Task A_file_that_was_changed_after_it_ran_never_runs_again_and_a_later_one_does()
    {
        var world = new HeldMemberWorld();
        Put($"Migrations/{First}.json", AddDue);
        await StartAsync(world);
        Put($"Migrations/{First}.json", AddDue.Replace("\"date\"", "\"datetime\""));
        Put($"Migrations/{Second}.json", Rename("Subject"));
        Assert.Equal([First, Second], await StartAsync(world));
        var fields = await FieldsAsync(world);
        Assert.Equal(("Subject", "date"), ((string?)fields[0]!["title"]!["en"], (string?)fields[1]!["type"]));
    }

    [Fact]
    public async Task What_an_installation_changed_stays_and_is_listed_until_the_products_is_taken()
    {
        var world = new HeldMemberWorld();
        await StartAsync(world);
        await OwnTitleAsync(world, "Own");
        Put($"Migrations/{Second}.json", Rename("Subject"));
        await StartAsync(world);
        Assert.Equal("Own", (string?)(await FieldsAsync(world))[0]!["title"]!["en"]);
        var kept = Assert.Single(await KeptDefinitions.ReadAsync(world.New().Db, "en"));
        Assert.Equal(("Desk", "desk", "desk.task"), (kept.Title, kept.Module, kept.Model));

        Assert.True((await world.New().Workbench.ResetToShippedAsync(Task, HeldMemberWorld.User)).Success);
        Assert.Equal("Subject", (string?)(await FieldsAsync(world))[0]!["title"]!["en"]);
        Assert.Empty(await KeptDefinitions.ReadAsync(world.New().Db, "en"));
    }

    [Theory]
    [InlineData("/payload/fields/name", """ "add": { "slug": "name" } """)]                       // there already
    [InlineData("/payload/fields/gone", """ "remove": true """)]
    [InlineData("/payload/fields/due", """ "add": { "slug": "due" }, "after": "gone" """)]
    public void A_change_that_does_not_fit_stops_everything_and_names_the_file(string at, string what)
    {
        Put($"Migrations/{First}.json", Says(Change(at, what)));
        Assert.Contains(First, Assert.Throws<InvalidOperationException>(() => Package()).Message);
    }

    [Theory]
    [InlineData("task", """{ "title": { "en": "A", "fa": "ب" }, "back": "versions", "changes": [ { "kind": "model", "key": "a", "at": "/x", "remove": true } ] }""")]
    [InlineData(First, """{ "title": { "en": "A" }, "back": "versions", "changes": [ { "kind": "model", "key": "a", "at": "/x", "remove": true } ] }""")]
    [InlineData(First, """{ "title": { "en": "A", "fa": "ب" }, "changes": [ { "kind": "model", "key": "a", "at": "/x", "remove": true } ] }""")]
    [InlineData(First, """{ "title": { "en": "A", "fa": "ب" }, "back": "versions", "changes": [ { "kind": "model", "key": "a", "at": "/x", "add": 1, "change": 2 } ] }""")]
    [InlineData(First, """{ "title": { "en": "A", "fa": "ب" }, "back": "versions", "changes": [ { "kind": "model", "key": "a", "add": { "fields": [] } } ] }""")]
    public void A_file_says_what_changes_the_way_back_and_one_thing_for_each_change(string name, string text)
        => Assert.Throws<InvalidOperationException>(() => DefinitionMigration.Read(name, text));

    [Fact]
    public void The_pending_files_are_known_by_name_and_their_content_is_part_of_the_version()
    {
        InstallContent Now() => new(Seeds, [], []);
        var before = Now().Hash;
        Put($"Migrations/{Second}.json", Rename("Subject"));
        Put($"Migrations/{First}.json", AddDue);
        Assert.Equal([First, Second], Now().Migrations);
        Assert.NotEqual(before, Now().Hash);
    }

    [Fact]
    public async Task A_publish_on_the_machine_of_a_developer_writes_the_file_that_gives_the_same()
    {
        var world = new HeldMemberWorld();
        await StartAsync(world);
        await OwnTitleAsync(world, "Subject");
        var folder = Path.Combine(_root.FullName, "Migrations");
        await new DefinitionMigrationWriter(world.New().Db, folder).PublishedAsync("model", "desk.task", "core", HeldMemberWorld.User);
        Assert.EndsWith("_model_desk_task.json", Assert.Single(Directory.GetFiles(folder)), StringComparison.Ordinal);

        await new DefinitionMigrationWriter(world.New().Db, folder).PublishedAsync("model", "desk.task", "core", HeldMemberWorld.User);
        Assert.Single(Directory.GetFiles(folder));   // the source says it now
        await StartAsync(world);
        Assert.False((await world.New().RowAsync("model", "desk.task")).IsCustomized);   // the product ships what was published
    }

    [Fact]
    public void A_written_file_makes_the_one_definition_of_the_other()
    {
        static JsonObject O(string payload) => new() { ["title"] = JsonNode.Parse("""{ "en": "Desk", "fa": "میز" }"""), ["payload"] = JsonNode.Parse(payload) };
        var before = O("""{ "fields": [ { "slug": "a" }, { "slug": "b", "size": 1 }, { "slug": "c" } ], "rules": [ 1, 2 ], "shared": { "x": 1 }, "old": {} }""");
        var now = O("""{ "fields": [ { "slug": "new" }, { "slug": "c" }, { "slug": "b", "size": 2 }, { "slug": "last" } ], "rules": [ 2 ], "shared": { "x": 2 } }""");
        var file = DefinitionMigration.Read(First, DefinitionMigration.Write("model", "desk.task", before, now)!);
        var definitions = new Dictionary<(string, string, string), SeedDefinition> { [("core", "model", "desk.task")] = new("", (JsonObject)before.DeepClone()) };
        file.Apply(definitions);
        Assert.True(JsonNode.DeepEquals(now, definitions.Values.Single().Envelope), definitions.Values.Single().Envelope.ToJsonString());
        Assert.Null(DefinitionMigration.Write("model", "desk.task", now, now));

        definitions.Clear();
        DefinitionMigration.Read(First, DefinitionMigration.Write("model", "desk.task", null, now)!).Apply(definitions);
        Assert.Equal("desk.task", (string?)definitions.Values.Single().Envelope["key"]);
    }
}
