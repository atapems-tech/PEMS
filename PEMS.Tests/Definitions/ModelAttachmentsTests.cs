using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (E7): the files of a record as a part of its model (<see cref="ModelAttachments"/>): the model property and its section, the upload handler <c>record.attach</c> up to the
/// write (the refusals in the old order and words), the list provider <c>record-attachments</c> without a record, and the download decision of <c>/Files</c> for a file a model owns.
/// Synthetic model <c>desk.ticket</c> on the link column MOCId; fakes and the in-memory context only (the reads of the record itself are SQL: <see cref="ModelAttachmentsSqlTests"/>).
/// </summary>
public sealed class ModelAttachmentsTests
{
    private const string Spec = """{ "link": "MOCId", "folder": "moc", "profile": "attachment", "maxFileMb": 1 }""";

    private static string Model(string? attachments = Spec) => """
        { "fields": [ { "slug": "title", "type": "text", "maxLength": 100, "title": { "en": "Title", "fa": "عنوان" } } ]
        """ + (attachments is null ? "" : ", \"attachments\": " + attachments) + " }";

    private static JsonObject P(string json) => (JsonObject)JsonNode.Parse(json)!;

    private sealed class Access(bool allow) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allow);
    }

    private sealed class Guard(UploadCheckResult answer) : IUploadGuard
    {
        public UploadProfile? Asked;
        public Task<UploadCheckResult> CheckAsync(UploadProfile profile, string? fileName, string? declaredContentType, long length, Func<Stream> openRead, CancellationToken cancellationToken = default)
        {
            Asked = profile;
            return Task.FromResult(answer);
        }
    }

    private sealed class Storage : IFileStorageService
    {
        public Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content) => throw new NotSupportedException();   // never reached by a refusal
        public Task<Stream> OpenReadAsync(string key) => Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
        public Task<bool> ExistsAsync(string key) => Task.FromResult(true);
        public Task DeleteAsync(string key) => throw new NotSupportedException();
    }

    private static ServiceProvider Services(bool allow, string modelPayload, PEMSDbContext? db = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition(SlugKinds.Model, "desk.ticket", "core", 1, modelPayload, "m1")));
        services.AddSingleton<IDefinitionAccess>(new Access(allow));
        services.AddScoped<RecordTypeRegistry>();
        services.AddSingleton<IFileStorageService>(new Storage());
        if (db is not null) services.AddSingleton(db);
        return services.BuildServiceProvider();
    }

    private static readonly JsonObject Attach = P("""{ "recordType": "desk.ticket", "id": "mocId", "nameField": "fileName" }""");

    private static ActionInvocation Upload(params UploadedFile[] files)
        => new(new Dictionary<string, string?> { ["mocId"] = "7", ["fileName"] = "plan.pdf" }, "en", ["Staff"], "hamid", Attach.DeepClone().AsObject(), Files: files);

    private static UploadedFile File(string name, long length) => new("file", name, "application/pdf", length, () => new MemoryStream(new byte[Math.Min(length, 16)]));

    private static string En(PEMS.UI.Abstractions.TranslatableText? text) => text!.Resolve(CultureInfo.GetCultureInfo("en"));

    // ---- the model part

    [Theory]
    [InlineData(Spec, null)]
    [InlineData("""{ "link": "LetterId", "folder": "letters/files" }""", null)]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "maxFileMb": 500 }""", null)]
    [InlineData("""[ "MOCId" ]""", "/attachments")]
    [InlineData("""{ "folder": "moc" }""", "/attachments/link")]
    [InlineData("""{ "link": "Nope", "folder": "moc" }""", "/attachments/link")]
    [InlineData("""{ "link": "FileName", "folder": "moc" }""", "/attachments/link")]        // text, not a record key
    [InlineData("""{ "link": "UploadedById", "folder": "moc" }""", "/attachments/link")]    // the uploader, not an owning record
    [InlineData("""{ "link": "AttachmentId", "folder": "moc" }""", "/attachments/link")]
    [InlineData("""{ "link": "MOCId" }""", "/attachments/folder")]
    [InlineData("""{ "link": "MOCId", "folder": "../moc" }""", "/attachments/folder")]
    [InlineData("""{ "link": "MOCId", "folder": "Moc" }""", "/attachments/folder")]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "profile": "exe" }""", "/attachments/profile")]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "profile": "licenceFile" }""", "/attachments/profile")]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "maxFileMb": 0 }""", "/attachments/maxFileMb")]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "maxFileMb": 501 }""", "/attachments/maxFileMb")]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "maxFileMb": "20" }""", "/attachments/maxFileMb")]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "table": "x" }""", "/attachments/table")]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "access": { "rules": [{ "everyone": true, "where": { "noEmployee": true } }] } }""", null)]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "access": { "rules": [] } }""", "/attachments/access/rules")]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "access": { "rules": [{ "everyone": true, "where": { "nope": 1 } }] } }""", "/attachments/access/rules/0/where/nope")]
    [InlineData("""{ "link": "MOCId", "folder": "moc", "access": { "rules": [{ "everyone": true, "where": { "noEmployee": false } }] } }""", "/attachments/access/rules/0/where/noEmployee")]
    [InlineData("""{ "fields": ["title"] }""", "/attachments/fields/0")]                     // SCRUM-1417: a text holds no file number
    [InlineData("""{ "fields": [] }""", "/attachments/fields")]
    [InlineData("""{ "fields": ["title"], "folder": "moc" }""", "/attachments/folder")]
    [InlineData("""{ "own": ["IntakeProjectId"] }""", null)]
    [InlineData("""{ "own": ["FileName"] }""", "/attachments/own/0")]
    public void The_model_checks_its_attachments_at_their_pointer(string attachments, string? pointer)
    {
        var errors = new ModelDefinitionKind().Validate(Model(attachments), new DefinitionLimits());
        if (pointer is null) Assert.DoesNotContain(errors, e => e.Pointer.StartsWith("/attachments", StringComparison.Ordinal));
        else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Fact]
    public void A_model_reads_its_attachments_with_the_defaults()
    {
        Assert.Equal(new ModelAttachmentSpec("MOCId", "moc", "attachment", 1), ModelAttachments.Of(Model()));
        Assert.Equal(new ModelAttachmentSpec("LetterId", "letters", "attachment", null), ModelAttachments.Parse(P("""{ "link": "LetterId", "folder": "letters" }""")));
        Assert.Null(ModelAttachments.Of(Model(null)));
        Assert.Equal(UploadProfile.Attachment, ModelAttachments.ProfileOf("attachment"));
        Assert.Equal(UploadProfile.Pdf, ModelAttachments.ProfileOf("pdf"));
        Assert.Null(ModelAttachments.ProfileOf("licenceFile"));
    }

    [Fact]
    public void A_sectioned_model_gives_its_attachments_from_the_storage_section()
    {
        var container = P("""
            { "model": { "module": "desk", "slug": "ticket" },
              "storage": { "attachments": { "link": "MOCId", "folder": "moc", "maxFileMb": 20 } },
              "fields": [ { "slug": "title", "type": "text", "title": { "en": "Title", "fa": "عنوان" } } ] }
            """);
        var expanded = DefinitionSections.Expand(DefinitionSections.Model, "desk.ticket", container);
        Assert.Empty(expanded.Problems);
        var head = Assert.Single(expanded.Definitions, d => d.Own);
        Assert.Equal(new ModelAttachmentSpec("MOCId", "moc", "attachment", 20), ModelAttachments.Of(head.PayloadJson));
        Assert.True(DefinitionSections.IsSectioned(DefinitionSections.Model, container));
        Assert.False(DefinitionSections.IsSectioned(DefinitionSections.Model, P(Model())));   // the flat property keeps a flat model flat
    }

    [Fact]
    public void A_file_belongs_to_each_model_that_declares_the_column_it_fills()
    {
        var file = new DocumentAttachment { MOCId = 7 };
        var models = new[]
        {
            ("desk.ticket", Model()), ("desk.note", Model(null)), ("desk.letter", Model("""{ "link": "LetterId", "folder": "letters" }""")), ("not-a-model", Model()),
        };
        Assert.Equal(new[] { ("desk.ticket", 7) }, ModelAttachments.Owners(file, models).Select(o => (o.Model, o.Id)));
        Assert.Empty(ModelAttachments.Owners(new DocumentAttachment { LetterId = null, DocumentId = 3 }, models));
        Assert.Equal(7, ModelAttachments.LinkOf(file, "MOCId"));
        Assert.Null(ModelAttachments.LinkOf(file, "LetterId"));
    }

    [Theory]
    [InlineData("plan.pdf", "guard.pdf", "x.pdf", "plan.pdf")]
    [InlineData(@"C:\work\plan.pdf", "guard.pdf", "x.pdf", "plan.pdf")]     // the last part of a typed path
    [InlineData("  ", "guard.pdf", "x.pdf", "guard.pdf")]                   // no typed name: the name the guard gave the file
    [InlineData(null, null, "dir/x.pdf", "x.pdf")]
    public void The_stored_name_is_the_typed_one_else_the_files_own(string? typed, string? checkedName, string uploaded, string expected)
        => Assert.Equal(expected, ModelAttachments.NameOf(typed, checkedName, uploaded));

    // ---- the upload handler, up to the write

    [Theory]
    [InlineData("""{ "recordType": "desk.ticket", "id": "mocId", "file": "file", "nameField": "fileName" }""", null)]
    [InlineData("""{ "recordType": "desk.ticket" }""", null)]
    [InlineData("""{ "recordType": "ticket" }""", "/recordType")]
    [InlineData("""{ }""", "/recordType")]
    [InlineData("""{ "recordType": "desk.ticket", "id": "1x" }""", "/id")]
    [InlineData("""{ "recordType": "desk.ticket", "folder": "moc" }""", "/folder")]
    public void The_upload_handler_checks_its_settings(string parameters, string? pointer)
    {
        var errors = new RecordAttachAction(null!, null!).ValidateParameters(P(parameters));
        if (pointer is null) Assert.Empty(errors);
        else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Fact]
    public async Task A_user_without_the_models_read_right_may_not_attach()
    {
        await using var services = Services(allow: false, Model());
        var action = new RecordAttachAction(new Guard(UploadCheckResult.Accept("a.pdf")), services.GetRequiredService<IServiceScopeFactory>());
        Assert.False(await action.MayAsync(Upload(File("a.pdf", 10)), default));
        var outcome = await action.ExecuteAsync(Upload(File("a.pdf", 10)), default);
        Assert.False(outcome.Ok);
        Assert.Equal("You may not do this.", En(outcome.FormError));
    }

    [Fact]
    public async Task A_model_without_attachments_is_not_set_up_for_files()
    {
        await using var services = Services(allow: true, Model(null));
        var outcome = await new RecordAttachAction(new Guard(UploadCheckResult.Accept("a.pdf")), services.GetRequiredService<IServiceScopeFactory>()).ExecuteAsync(Upload(File("a.pdf", 10)), default);
        Assert.Equal("The action is not set up.", En(outcome.FormError));
    }

    [Fact]
    public async Task The_upload_is_refused_in_the_old_order_and_words_before_anything_is_stored()
    {
        await using var services = Services(allow: true, Model());
        var scopes = services.GetRequiredService<IServiceScopeFactory>();

        var none = await new RecordAttachAction(new Guard(UploadCheckResult.Accept("a.pdf")), scopes).ExecuteAsync(Upload(File("a.pdf", 0)), default);   // an empty field is no file
        Assert.Equal("Choose a file.", En(none.FieldErrors!["file"]));

        var big = await new RecordAttachAction(new Guard(UploadCheckResult.Accept("big.pdf")), scopes).ExecuteAsync(Upload(File("big.pdf", 1024L * 1024L + 1)), default);   // the model's 1 MB
        Assert.Equal("File big.pdf is larger than 1 MB.", En(big.FieldErrors!["file"]));
        Assert.Equal("حجم فایل big.pdf بیش از 1 مگابایت است.", big.FieldErrors!["file"].Resolve(CultureInfo.GetCultureInfo("fa")));

        var guard = new Guard(UploadCheckResult.Reject(UploadErrors.TypeNotAllowed, "run.exe"));
        var refused = await new RecordAttachAction(guard, scopes).ExecuteAsync(Upload(File("run.exe", 10)), default);
        Assert.Equal("File run.exe was refused (TypeNotAllowed).", En(refused.FieldErrors!["file"]));
        Assert.Equal(UploadProfile.Attachment, guard.Asked);   // the model's profile
    }

    // ---- the list provider

    [Theory]
    [InlineData("""{ "recordType": "desk.ticket" }""", null)]
    [InlineData("""{ }""", "/recordType")]
    [InlineData("""{ "recordType": "desk.ticket", "link": "MOCId" }""", "/link")]
    public void The_list_provider_checks_its_settings(string parameters, string? pointer)
    {
        var errors = new RecordAttachmentsProvider(null!).ValidateParameters(P(parameters));
        if (pointer is null) Assert.Empty(errors);
        else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Theory]
    [InlineData("f.id", "12", 12)]
    [InlineData("f.id", "eq:12", 12)]
    [InlineData("f.id", "۱۲", 12)]
    [InlineData("f.id", "0", null)]
    [InlineData("f.id", "x", null)]
    [InlineData("f.title", "12", null)]
    public void The_record_of_a_list_is_its_id_filter(string name, string value, int? expected)
    {
        var grid = PEMS.Application.Grids.GridRequest.FromQuery([new KeyValuePair<string, string?>(name, value)]);
        Assert.Equal(expected, RecordAttachmentsProvider.RecordId(grid));
    }

    [Fact]
    public async Task The_list_is_closed_without_the_read_right_and_empty_without_a_record()
    {
        var parameters = new Dictionary<string, string?> { ["recordType"] = "desk.ticket" };
        await using (var closed = Services(allow: false, Model()))
            Assert.False(await new RecordAttachmentsProvider(closed.GetRequiredService<IServiceScopeFactory>()).MayAsync(
                new GridDataRequest(PEMS.Application.Grids.GridRequest.FromQuery([]), "en", ["Staff"], "hamid", parameters), default));

        await using var open = Services(allow: true, Model());
        var provider = new RecordAttachmentsProvider(open.GetRequiredService<IServiceScopeFactory>());
        var (items, total) = await provider.QueryAsync(new GridDataRequest(PEMS.Application.Grids.GridRequest.FromQuery([]), "en", ["Staff"], "hamid", parameters), default);
        Assert.Empty(items);
        Assert.Equal(0, total);
    }

    // ---- the download decision

    [Fact]
    public async Task A_file_of_a_model_is_closed_to_who_may_not_read_the_model_and_so_is_a_file_of_no_model()
    {
        await using var ctx = PemsDbContextFactory.CreateInMemory($"ModelFiles_{Guid.NewGuid():N}");
        var owned = new DocumentAttachment { MOCId = 7, FileName = "plan.pdf", FileExtension = ".pdf", FilePath = "moc/plan.pdf", IsActive = true };
        var loose = new DocumentAttachment { FileName = "note.txt", FileExtension = ".txt", FilePath = "misc/note.txt", IsActive = true };
        ctx.DocumentAttachments.AddRange(owned, loose);
        await ctx.SaveChangesAsync();

        await using var denied = Services(allow: false, Model(), ctx);
        var access = new ModelAttachmentAccess(denied);
        Assert.False(await access.MayReadAsync(owned, ["Staff"], "hamid", default));
        Assert.Null(await access.MayReadAsync(loose, ["Staff"], "hamid", default));   // no model owns it

        FilesController Controller() => new(ctx, new FakeCurrentUserService { UserName = "hamid", Roles = ["Staff"] }, new Storage(), access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        Assert.IsType<ForbidResult>(await Controller().Download(owned.AttachmentId));
        Assert.IsType<ForbidResult>(await Controller().Preview(owned.AttachmentId));
        Assert.IsType<ForbidResult>(await Controller().Download(loose.AttachmentId));   // SCRUM-1417: a file no model opens is closed

        await using var noModel = Services(allow: false, Model(null), ctx);   // SCRUM-1402: no model declares the column: nobody can say who may read the record, so the file stays closed
        access = new ModelAttachmentAccess(noModel);
        Assert.Null(await access.MayReadAsync(owned, ["Staff"], "hamid", default));
        Assert.IsType<ForbidResult>(await Controller().Download(owned.AttachmentId));
        Assert.IsType<ForbidResult>(await Controller().Download(loose.AttachmentId));   // SCRUM-1417: a file no model opens is closed
    }
}
