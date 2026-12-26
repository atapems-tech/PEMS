using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (E7), heavy: the files of a model's record on a throwaway SQL Server database. A synthetic model <c>desk.ticket</c> whose rows a <c>Staff</c> user sees only when he created
/// them; its files are linked by the column RoutedEntityId (no foreign key, so the synthetic ids fit). The upload writes the row as the old MOC upload did, the list shows the files of a
/// readable record only, and the download decision follows the record's row access. Written now, run with the heavy tier after R17.
/// </summary>
public sealed class ModelAttachmentsSqlTests
{
    private const string Payload = """
        { "fields": [ { "slug": "title", "type": "text", "maxLength": 100, "title": { "en": "Title", "fa": "عنوان" } } ],
          "rowAccess": [ { "roles": [ "Staff" ], "where": { "created-by": "$user" } } ],
          "attachments": { "link": "RoutedEntityId", "folder": "desk/files", "profile": "attachment", "maxFileMb": 20 } }
        """;

    private sealed class Accept : IUploadGuard
    {
        public Task<UploadCheckResult> CheckAsync(UploadProfile profile, string? fileName, string? declaredContentType, long length, Func<Stream> openRead, CancellationToken cancellationToken = default)
            => Task.FromResult(UploadCheckResult.Accept(fileName ?? "x"));
    }

    private sealed class Storage : IFileStorageService
    {
        public readonly List<(string Folder, string Name)> Saved = [];
        public Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content) { Saved.Add((logicalFolder, originalFileName)); return Task.FromResult(logicalFolder + "/k" + Saved.Count + Path.GetExtension(originalFileName)); }
        public Task<Stream> OpenReadAsync(string key) => Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
        public Task<bool> ExistsAsync(string key) => Task.FromResult(true);
        public Task DeleteAsync(string key) => Task.CompletedTask;
    }

    /// <summary>SCRUM-1417: a file no link column ties to a record opens for whoever may read a record that holds its number; a file nobody holds is closed.</summary>
    [Fact]
    public async Task A_file_a_field_holds_opens_for_the_readers_of_the_record()
    {
        const string payload = """
            { "fields": [ { "slug": "paper", "type": "number", "title": { "en": "Paper", "fa": "برگه" } } ],
              "rowAccess": [ { "roles": [ "Staff" ], "where": { "created-by": "$user" } } ],
              "attachments": { "fields": [ "paper" ] } }
            """;
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using (var setup = sql.NewContext())
            foreach (var statement in new[] { ModelSql.EnsureSchema("desk"), ModelSql.CreateTable(ModelTable.Parse("desk", "note", JsonNode.Parse(payload)!.AsObject())) })
                await setup.Database.ExecuteSqlRawAsync(statement);
        await using var services = new ServiceCollection()
            .AddScoped<PEMSDbContext>(_ => sql.NewContext())
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition(SlugKinds.Model, "desk.note", "core", 1, payload, "m1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddScoped<RecordTypeRegistry>()
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        PEMS.Domain.Entities.DocumentAttachment File(string name) => new() { FileName = name, FileExtension = ".pdf", FilePath = "desk/" + name, AIStatus = "NotApplicable" };
        var (held, loose) = (File("held.pdf"), File("loose.pdf"));
        db.DocumentAttachments.AddRange(held, loose);
        await db.SaveChangesAsync();
        var values = new Dictionary<string, object?>(StringComparer.Ordinal) { ["paper"] = (decimal)held.AttachmentId };
        Assert.Null(await RecordWrites.CreateAsync(scope.ServiceProvider, db, ModelRecords.Parse("desk", "note", payload), values, "hamid", ["Staff"], null, default));

        var access = new ModelAttachmentAccess(scope.ServiceProvider);
        Assert.True(await access.MayOpenAsync(held, ["Staff"], "hamid", default));
        Assert.False(await access.MayOpenAsync(held, ["Staff"], "sara", default));
        Assert.False(await access.MayOpenAsync(loose, ["Staff"], "hamid", default));
    }

    [Fact]
    public async Task A_file_is_written_listed_and_opened_by_the_records_row_access()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using (var setup = sql.NewContext())
            foreach (var statement in new[] { ModelSql.EnsureSchema("desk"), ModelSql.CreateTable(ModelTable.Parse("desk", "ticket", JsonNode.Parse(Payload)!.AsObject())) })
                await setup.Database.ExecuteSqlRawAsync(statement);

        var storage = new Storage();
        var services = new ServiceCollection()
            .AddScoped<PEMSDbContext>(_ => sql.NewContext())
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition(SlugKinds.Model, "desk.ticket", "core", 1, Payload, "m1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddScoped<RecordTypeRegistry>()
            .AddSingleton<IFileStorageService>(storage)
            .BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var type = ModelRecords.Parse("desk", "ticket", Payload);

        int mine, theirs;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
            var a = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Mine" };
            Assert.Null(await RecordWrites.CreateAsync(scope.ServiceProvider, db, type, a, "hamid", ["Staff"], null, default));
            var b = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Theirs" };
            Assert.Null(await RecordWrites.CreateAsync(scope.ServiceProvider, db, type, b, "sara", ["Staff"], null, default));
            (mine, theirs) = (Convert.ToInt32(a["id"], CultureInfo.InvariantCulture), Convert.ToInt32(b["id"], CultureInfo.InvariantCulture));
        }

        var attach = new RecordAttachAction(new Accept(), scopes);
        ActionInvocation Upload(int id) => new(new Dictionary<string, string?> { ["recordId"] = id.ToString(CultureInfo.InvariantCulture), ["fileName"] = "plan.pdf" }, "en", ["Staff"], "hamid",
            (JsonObject)JsonNode.Parse("""{ "recordType": "desk.ticket", "id": "recordId", "nameField": "fileName" }""")!,
            Files: [new UploadedFile("file", "scan.pdf", "application/pdf", 3, () => new MemoryStream([1, 2, 3]))]);

        var added = await attach.ExecuteAsync(Upload(mine), default);
        Assert.True(added.Ok);
        Assert.Equal(("desk/files", "plan.pdf"), Assert.Single(storage.Saved));
        Assert.Equal("The record no longer exists.", (await attach.ExecuteAsync(Upload(theirs), default)).FormError!.Resolve(CultureInfo.GetCultureInfo("en")));   // a record he does not see
        Assert.Single(storage.Saved);   // nothing stored for it

        int fileId;
        await using (var db = sql.NewContext())
        {
            var row = await db.DocumentAttachments.AsNoTracking().SingleAsync(a => a.RoutedEntityId == mine);
            Assert.Equal(("plan.pdf", ".pdf", "desk/files/k1.pdf", 3L, "application/octet-stream", "NotApplicable", true), (row.FileName, row.FileExtension, row.FilePath, row.FileSize, row.MimeType, row.AIStatus, row.IsActive));
            fileId = row.AttachmentId;
            Assert.Equal(added.Returned!["attachmentId"], fileId.ToString(CultureInfo.InvariantCulture));
        }

        var provider = new RecordAttachmentsProvider(scopes);
        var parameters = new Dictionary<string, string?> { ["recordType"] = "desk.ticket" };
        GridDataRequest List(int id, string user) => new(PEMS.Application.Grids.GridRequest.FromQuery([new KeyValuePair<string, string?>("f.id", id.ToString(CultureInfo.InvariantCulture))]), "en", ["Staff"], user, parameters);
        Assert.Equal(1, (await provider.QueryAsync(List(mine, "hamid"), default)).Total);
        Assert.Equal(0, (await provider.QueryAsync(List(mine, "sara"), default)).Total);   // sara does not see hamid's ticket, so not its files

        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
            var file = await db.DocumentAttachments.AsNoTracking().SingleAsync(a => a.AttachmentId == fileId);
            var access = new ModelAttachmentAccess(scope.ServiceProvider);
            Assert.True(await access.MayReadAsync(file, ["Staff"], "hamid", default));
            Assert.False(await access.MayReadAsync(file, ["Staff"], "sara", default));
        }
    }
}
