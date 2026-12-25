using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Security;

/// <summary>
/// SCRUM-767, SCRUM-1402: the files of the records whose shipped model declares them (letters, technical queries, MOCs), as far as no record is read: which model owns a file, and that a file
/// stays closed when its model is not served. Who opens the file of which letter is SQL (<see cref="LetterFileAccessSqlTests"/>).
/// </summary>
public class LetterFileAccessTests
{
    private const string Letter = "correspondence.letter", Query = "documents.technical-query", Moc = "moc.change";

    [Theory]
    [InlineData(Letter)]
    [InlineData(Query)]
    [InlineData(Moc)]
    public void The_shipped_model_owns_the_files_of_its_records(string model)
        => Assert.Equal(new[] { (model, 7) }, ModelAttachments.Owners(FileOf(model), new[] { Letter, Query, Moc }.Select(m => (m, RecordFileRig.Shipped(m).PayloadJson))));

    [Theory]
    [InlineData(Letter, "correspondence")]
    [InlineData(Query, "documents")]
    [InlineData(Moc, "moc")]
    public async Task The_file_of_a_switched_off_module_is_closed(string model, string module) => await ClosedAsync(model, StubDefinitions.Without(module, RecordFileRig.Shipped(model)));

    [Theory]
    [InlineData(Letter)]
    [InlineData(Query)]
    [InlineData(Moc)]
    public async Task The_file_of_a_model_that_is_not_published_is_closed(string model) => await ClosedAsync(model, StubDefinitions.Without(null));

    [Fact]
    public async Task A_file_without_an_owning_record_keeps_the_rules_of_the_controller()
    {
        await using var db = PemsDbContextFactory.CreateInMemory($"LetterFile_{Guid.NewGuid():N}");
        var definitions = StubDefinitions.Without("correspondence", RecordFileRig.Shipped(Letter));
        foreach (var file in new[] { new DocumentAttachment(), new DocumentAttachment { UploadedById = 3 }, new DocumentAttachment { IntakeProjectId = 4, RoutedEntityId = 5 }, new DocumentAttachment { DocumentRevisionId = 6 } })
            Assert.All(await RecordFileRig.OpenAsync(db, file, definitions, "sara", "Engineer"), answer => Assert.IsType<FileStreamResult>(answer));
    }

    [Fact]
    public void A_removed_record_is_not_there()
    {
        Assert.False(ModelAttachments.IsThere(null));
        Assert.False(ModelAttachments.IsThere(new Dictionary<string, object?> { ["id"] = 7, ["is-active"] = false }));
        Assert.True(ModelAttachments.IsThere(new Dictionary<string, object?> { ["id"] = 7, ["is-active"] = true }));
        Assert.True(ModelAttachments.IsThere(new Dictionary<string, object?> { ["id"] = 7 }));   // a model that never removes a row
    }

    private static async Task ClosedAsync(string model, IDefinitionStore definitions)
    {
        await using var db = PemsDbContextFactory.CreateInMemory($"LetterFile_{Guid.NewGuid():N}");
        Assert.All(await RecordFileRig.OpenAsync(db, FileOf(model), definitions, "sara", "SystemAdmin"), answer => Assert.IsType<ForbidResult>(answer));
    }

    /// <summary>A file of record 7 of the model, by the link column its shipped definition names.</summary>
    private static DocumentAttachment FileOf(string model)
    {
        var file = new DocumentAttachment();
        ModelAttachments.LinkProperty(ModelAttachments.Of(RecordFileRig.Shipped(model).PayloadJson)!.Link)!.SetValue(file, 7);
        return file;
    }
}

/// <summary>The files controller over a set of definitions, with the letter rights of the test roles: every role but the visitor views letters, the manager approves them.</summary>
internal static class RecordFileRig
{
    public const string Reader = "Engineer", Manager = "ContractManager", NoRights = "Visitor";

    public static PublishedDefinition Shipped(string model) => new(SlugKinds.Model, model, "core", 1, ShippedDefinitions.Payload("model", model).ToJsonString(), "m1");

    /// <summary>Stores <paramref name="file"/> as a text file and gives the answers of its download and its preview.</summary>
    public static async Task<IActionResult[]> OpenAsync(PEMSDbContext db, DocumentAttachment file, IDefinitionStore definitions, string userName, string role)
    {
        (file.FileName, file.FileExtension, file.FilePath, file.MimeType, file.AIStatus) = ("note.txt", ".txt", "files/note.txt", "text/plain", "NotApplicable");
        db.DocumentAttachments.Add(file);
        await db.SaveChangesAsync();
        await using var services = new ServiceCollection().AddSingleton(db).AddSingleton(definitions).AddSingleton<IDefinitionAccess, Rights>().AddScoped<RecordTypeRegistry>().BuildServiceProvider();
        FilesController Files() => new(db, new FakeCurrentUserService { UserName = userName, Roles = [role] }, null!, new Storage(), new ModelAttachmentAccess(services))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        return [await Files().Download(file.AttachmentId), await Files().Preview(file.AttachmentId)];
    }

    private sealed class Rights : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission switch { null => true, "Correspondence.View" => !roles.Contains(NoRights), "Correspondence.Approve" => roles.Contains(Manager), _ => false });
    }

    private sealed class Storage : IFileStorageService
    {
        public Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content) => throw new NotSupportedException();
        public Task<Stream> OpenReadAsync(string key) => Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
        public Task<bool> ExistsAsync(string key) => Task.FromResult(true);
        public Task DeleteAsync(string key) => throw new NotSupportedException();
    }
}
