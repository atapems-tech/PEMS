using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Services;

namespace PEMS.Tests.Definitions;

/// <summary>The version of a module: what its definition may say, and what an installation shows of it.</summary>
public sealed class ModuleReleaseTests
{
    private const string Good = """{ "version": "1.4.2", "fits": { "from": "2027.1.0", "to": "2027.3.9" }, "changes": { "en": "New.", "fa": "تازه." } }""";

    [Theory]
    [InlineData(Good, null)]
    [InlineData("""{ "version": "1.0.0", "fits": { "from": "2027.1.0" }, "changes": { "en": "New.", "fa": "تازه." } }""", null)]
    [InlineData("""{ "version": "1.4", "fits": { "from": "2027.1.0" }, "changes": { "en": "New.", "fa": "تازه." } }""", "/release/version")]
    [InlineData("""{ "version": "1.0.0", "fits": { "from": "2027.2.0", "to": "2027.1.0" }, "changes": { "en": "New.", "fa": "تازه." } }""", "/release/fits/to")]
    [InlineData("""{ "version": "1.0.0", "fits": { "from": "2027.1.0" }, "changes": { "en": "New." } }""", "/release/changes")]
    [InlineData("""{ "version": "1.0.0" }""", "/release")]
    public void A_release_says_its_version_what_it_fits_and_what_is_new(string release, string? refusedAt)
    {
        var problems = DefinitionSections.Expand("module", "desk", (JsonObject)JsonNode.Parse($$"""{ "release": {{release}} }""")!).Problems;
        Assert.Equal(refusedAt, problems.FirstOrDefault()?.Pointer);
    }

    [Fact]
    public void The_release_is_read_whole_and_gives_a_module_without_settings_no_head()
    {
        var module = (JsonObject)JsonNode.Parse($$"""{ "module": { "slug": "desk" }, "release": {{Good}} }""")!;
        Assert.Empty(DefinitionSections.Unread("module", module));
        Assert.Null(DefinitionSections.Head("module", "desk", module));
        var read = ModuleRelease.Of(module)!;
        Assert.Equal(("1.4.2", "2027.1.0", "2027.3.9"), (read.Version, read.Fits.From, read.Fits.To));
        Assert.Null(ModuleRelease.Of([]));
    }

    [Fact]
    public async Task An_installation_shows_the_core_and_its_modules_and_where_something_was_changed()
    {
        var world = new HeldMemberWorld();
        var package = HeldMemberWorld.Package().Select(d => d.Kind != "module" ? d : d with
        {
            PayloadJson = ((JsonObject)JsonNode.Parse(d.PayloadJson)!).With("release", JsonNode.Parse(Good)!).ToJsonString(),
        }).ToList();
        var request = world.New();
        var shipped = await request.Definitions.ShipAsync(package, "system");
        Assert.True(shipped.Ok, string.Join(" | ", shipped.Problems));

        var rows = await request.GridAsync(scopes => new InstalledVersionsProvider(scopes), null);
        Assert.Equal([("product", DefinitionPackages.ProductVersion), ("desk", "1.4.2")], rows.Select(r => ((string)r["key"]!, (string)r["version"]!)));
        Assert.Equal(("2027.1.0", "2027.3.9", "New.", false), (rows[1]["from"], rows[1]["to"], rows[1]["changes"], rows[1]["changedHere"]));

        request.Db.Definitions.Single(d => d.Kind == "model" && d.Key == "desk.task").IsCustomized = true;
        await request.Db.SaveChangesAsync();
        rows = await request.GridAsync(scopes => new InstalledVersionsProvider(scopes), null);
        Assert.Equal([false, true], rows.Select(r => (bool)r["changedHere"]!));
    }

    [Fact]
    public async Task The_history_shows_what_was_installed_and_not_the_steps_of_a_start()   // SCRUM-291
    {
        var request = new HeldMemberWorld().New();
        request.Db.AppliedPackages.AddRange(
            new PEMS.Domain.Entities.AppliedPackage { Kind = "product", Version = "2027.1.0", Succeeded = true, PackageHash = "a" },
            new PEMS.Domain.Entities.AppliedPackage { Kind = "conversion", Succeeded = true, PackageHash = "b" });
        await request.Db.SaveChangesAsync();
        var rows = await request.GridAsync(scopes => new UpdateHistoryProvider(new PEMS.Web.Updates.ProgramUpdates(null, "program", "2027.1.0"), scopes), null);
        Assert.Equal(("Program", "2027.1.0", "Installed"), (rows.Single()["what"], rows.Single()["to"], rows.Single()["result"]));
    }
}

file static class ReleaseJson
{
    public static JsonObject With(this JsonObject o, string name, JsonNode value)
    {
        o[name] = value;
        return o;
    }
}
