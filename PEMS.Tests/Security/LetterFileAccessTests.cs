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
        => Assert.Equal(new[] { (model, 7) }, ModelAttachments.Owners(FileOf(model), new[] { Letter, Query, Moc }.Select(m => (m, RecordFileRig.Shipped(m).PayloadJson))).Select(o => (o.Model, o.Id)));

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

    /// <summary>SCRUM-1415: a file of a document is judged by the model of its kind: an engineering document asks the discipline, a vendor or contract document any signed-in user. The model of all documents has no rule: it holds every kind, so it would open what the kind closes.</summary>
    [Fact]
    public void The_files_of_a_document_open_by_the_rule_of_its_models()
    {
        using var db = PemsDbContextFactory.CreateInMemory($"LetterFile_{Guid.NewGuid():N}");
        string[] models = ["documents.item", "supply.contract-document", "vdr.item"];
        var owners = ModelAttachments.Owners(new DocumentAttachment { DocumentId = 7 }, models.Select(m => (m, RecordFileRig.Shipped(m).PayloadJson)));
        Assert.Equal(models.Select(m => (m, 7)), owners.Select(o => (o.Model, o.Id)));
        Assert.Null(ModelAttachments.Of(RecordFileRig.Shipped("documents.document").PayloadJson));

        string? Rule(string key, params string[] permissions)
        {
            var name = key.Split('.');
            var model = ModelRecords.Parse(name[0], name[1], ShippedDefinitions.Payload("model", key));
            Assert.Empty(ModelAdoptions.Register(model, EntityCatalog.Default(), db.Model));   // the columns of the adopted table, as at start
            var type = RecordRowAccess.With(model, owners.Single(o => o.Model == key).Spec.Access!);
            return RecordRowAccess.Condition(type with { RowBound = new RowAccessBound(permissions.ToHashSet(), new Dictionary<string, AdoptedTable?>()) }, ["Engineer"], "sara", _ => "@p");
        }
        Assert.Null(Rule("supply.contract-document"));   // null: every row
        Assert.Null(Rule("vdr.item"));
        Assert.Null(Rule("documents.item", "EngineeringDocuments.ViewAllDisciplines"));
        var own = Rule("documents.item");
        Assert.Contains("SELECT e.[DisciplineId] FROM [Employees]", own);
        Assert.Contains(" IS NULL OR ", own!.Replace("(", "").Replace(")", ""));   // a document without a discipline
        Assert.Contains("n_u.[EmployeeId] IS NULL", own);                            // an account without an employee
    }

    [Theory]
    [InlineData("documents,vdr")]
    [InlineData(null)]
    public async Task The_file_of_a_document_is_closed_when_no_document_model_is_served(string? off)
    {
        await using var db = PemsDbContextFactory.CreateInMemory($"LetterFile_{Guid.NewGuid():N}");
        var definitions = off is null ? StubDefinitions.Without(null) : StubDefinitions.Without(off, RecordFileRig.Shipped("documents.item"), RecordFileRig.Shipped("vdr.item"));
        Assert.All(await RecordFileRig.OpenAsync(db, new DocumentAttachment { DocumentId = 7 }, definitions, "sara", "SystemAdmin"), answer => Assert.IsType<ForbidResult>(answer));
    }

    /// <summary>SCRUM-1417: closed by default; before, every signed-in user opened such a file by its number.</summary>
    [Fact]
    public async Task A_file_no_served_model_opens_is_closed()
    {
        await using var db = PemsDbContextFactory.CreateInMemory($"LetterFile_{Guid.NewGuid():N}");
        var definitions = StubDefinitions.Without(null, RecordFileRig.Shipped(Letter));
        foreach (var file in new[] { new DocumentAttachment(), new DocumentAttachment { UploadedById = 3 }, new DocumentAttachment { IntakeProjectId = 4, RoutedEntityId = 5 }, new DocumentAttachment { DocumentRevisionId = 6 } })
            Assert.All(await RecordFileRig.OpenAsync(db, file, definitions, "sara", "SystemAdmin"), answer => Assert.IsType<ForbidResult>(answer));
    }

    /// <summary>SCRUM-1417: every shipped model whose record holds the number of a file says so, else that file would open for nobody; the model of the file table has the files no record holds.</summary>
    [Fact]
    public void The_shipped_models_say_which_files_they_hold()
    {
        var holders = ShippedDefinitions.All("model").Select(d => ModelAttachments.HolderOf(d.Key, d.Payload.ToJsonString())).OfType<ModelFileHolder>().ToDictionary(h => h.Model);
        Assert.Equal(["attachment", "reply-attachment"], holders["vdr.comment"].Fields);
        Assert.Equal(["main-file", "comment-sheet-file", "reply-sheet-file"], holders["vdr.submission"].Fields);
        Assert.Equal(["attachment"], holders["supply.procurement-communication"].Fields);
        Assert.Equal(["attachment-id"], holders["supply.contract-ntp"].Fields);
        Assert.Equal(["IntakeProjectId"], Assert.Single(holders.Values, h => h.Own is not null).Own);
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
        FilesController Files() => new(db, new FakeCurrentUserService { UserName = userName, Roles = [role] }, new Storage(), new ModelAttachmentAccess(services))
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
