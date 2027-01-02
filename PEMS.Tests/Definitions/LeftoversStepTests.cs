using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1566: what a new installation does not have goes into the archive and comes back from there. Synthetic definitions only.</summary>
public sealed class LeftoversStepTests
{
    private static readonly ShippedDefinition[] Package = [new("model", "desk.shipped", "core", "{}", null, "{}")];

    private static async Task PutAsync(PEMSDbContext db, string kind, string key, string by = "system", bool served = false, string payload = "{}", DefinitionStatus status = DefinitionStatus.Retired)
    {
        var def = new Definition { Kind = kind, Key = key, Origin = DefinitionOrigin.System, CreatedBy = "system", CreatedAtUtc = Clock.UtcNow };
        def.Versions.Add(new DefinitionVersion { VersionNumber = 1, Status = served ? DefinitionStatus.Published : status, PayloadJson = payload, ContentHash = "1", CreatedBy = by, CreatedAtUtc = Clock.UtcNow });
        db.Definitions.Add(def);
        await db.SaveChangesAsync();
        if (served) def.PublishedVersionId = def.Versions.Single().DefinitionVersionId;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Only_what_nobody_made_ships_or_names_is_left_over()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("leftovers-" + Guid.NewGuid());
        await PutAsync(db, "screen", "old-page");
        await PutAsync(db, "model", "desk.old");
        await PutAsync(db, "model", "desk.shipped");
        await PutAsync(db, "model", "desk.named");
        await PutAsync(db, "screen", "of-a-person", by: "tester");
        await PutAsync(db, "screen", "with-a-draft", status: DefinitionStatus.Draft);
        await PutAsync(db, "module", "desk", served: true, payload: """{ "contents": { "models": ["desk.named"] } }""");
        Assert.Equal(["desk.old", "old-page"], (await new LeftoversStep(Package).RowsAsync(CancellationToken.None, db)).Select(r => r.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task It_goes_into_the_archive_once_and_the_way_back_brings_it_back()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        await PutAsync(db, "model", "desk.old");
        await PutAsync(db, "module", "desk", served: true);
        await AdminDb.ExecuteAsync(db, "EXEC(N'CREATE SCHEMA [desk]'); EXEC(N'CREATE TABLE [desk].[old] ([id] int NOT NULL); INSERT INTO [desk].[old] VALUES (7)');", [], CancellationToken.None);
        const string here = "SELECT COUNT(*) FROM [dbo].[Definitions] WHERE [Key] = N'desk.old'";

        Assert.True(await ConversionStep.RunAsync(db, [new LeftoversStep(Package)], null));
        Assert.Equal((0, 1, 7), (await sql.ScalarIntAsync(here), await sql.ScalarIntAsync("SELECT COUNT(*) FROM [archive].[dbo.DefinitionVersions]"),
            await sql.ScalarIntAsync("SELECT MAX([id]) FROM [archive].[desk.old]")));
        Assert.False(await ConversionStep.RunAsync(db, [new LeftoversStep(Package)], null));

        await AdminDb.ExecuteAsync(db, await File.ReadAllTextAsync(Path.Combine(SupportedReleases.RepoRoot(), "tools", "definitions", "archive-undo.sql")), [], CancellationToken.None);
        Assert.Equal((1, 7), (await sql.ScalarIntAsync(here), await sql.ScalarIntAsync("SELECT MAX([id]) FROM [desk].[old]")));
    }
}
