using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (wave 2d, Vdr, builder b): the generic engine inputs of the Vdr hold, comment and FTP definitions: <c>file.ftp</c> and the <c>extension</c> that <c>file.upload</c> returns. Fakes only, no database.</summary>
public sealed class VdrInputsWave2dTests
{
    private sealed class Guard(UploadCheckResult? answer = null) : IUploadGuard
    {
        public Task<UploadCheckResult> CheckAsync(UploadProfile profile, string? fileName, string? declaredContentType, long length, Func<Stream> openRead, CancellationToken cancellationToken = default)
            => Task.FromResult(answer ?? UploadCheckResult.Accept(UploadPolicy.SafeFileName(fileName)));
    }

    private sealed class Ftp(bool fail = false) : IFtpUploadService
    {
        public List<(string Name, string Folder, int Bytes)> Sent { get; } = [];
        public async Task<string> UploadAsync(Stream fileStream, string fileName, string remoteFolder)
        {
            if (fail) throw new InvalidOperationException("not configured");
            using var copy = new MemoryStream();
            await fileStream.CopyToAsync(copy);
            Sent.Add((fileName, remoteFolder, (int)copy.Length));
            return "/base/" + remoteFolder + "/" + fileName;
        }
    }

    private sealed class Storage : IFileStorageService
    {
        public async Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content) { await content.CopyToAsync(Stream.Null); return logicalFolder + "/key"; }
        public Task<Stream> OpenReadAsync(string key) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(string key) => Task.FromResult(true);
        public Task DeleteAsync(string key) => Task.CompletedTask;
    }

    private static IServiceScopeFactory Scopes(Ftp? ftp = null, Storage? storage = null)
    {
        var services = new ServiceCollection();
        if (ftp is not null) services.AddSingleton<IFtpUploadService>(ftp);
        if (storage is not null) services.AddSingleton<IFileStorageService>(storage);
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private static ActionInvocation Invocation(string parameters, IReadOnlyList<UploadedFile>? files, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2, StringComparer.Ordinal), "en", ["Admin"], "hamid", (JsonObject)JsonNode.Parse(parameters)!, null, null, files);

    private static UploadedFile File(string field, string name, int bytes) => new(field, name, "application/pdf", bytes, () => new MemoryStream(new byte[bytes]));

    [Fact]
    public void FileUpload_ReturnsTheExtension_OfTheStoredName()
    {
        var action = new FileUploadAction(new Guard(), Scopes(storage: new Storage()));
        var done = action.ExecuteAsync(Invocation("""{ "field": "file", "profile": "attachment", "folder": "vdr/comments" }""", [File("file", "Sheet 1.PDF", 10)]), default).Result;
        Assert.True(done.Ok);
        Assert.Equal(".PDF", done.Returned!["extension"]);
        var none = action.ExecuteAsync(Invocation("""{ "field": "file", "profile": "attachment", "folder": "vdr/comments" }""", null), default).Result;
        Assert.True(none.Ok);
        Assert.Equal("", none.Returned!["extension"]);
    }

    [Fact]
    public void FileFtp_SendsTheFileToTheStepFolder_AndReturnsTheRemotePath()
    {
        var ftp = new Ftp();
        var action = new FtpUploadAction(new Guard(), Scopes(ftp));
        var done = action.ExecuteAsync(Invocation("""{ "field": "file", "required": true }""", [File("file", "doc.pdf", 7)], ("folder", "P1/Vendor/DOC-1")), default).Result;
        Assert.True(done.Ok);
        Assert.Equal("/base/P1/Vendor/DOC-1/doc.pdf", done.Returned!["remotePath"]);
        Assert.Equal([("doc.pdf", "P1/Vendor/DOC-1", 7)], ftp.Sent);
    }

    [Fact]
    public void FileFtp_WithoutAFile_IsRefusedWhenRequired_ElseSendsNothing()
    {
        var ftp = new Ftp();
        var action = new FtpUploadAction(new Guard(), Scopes(ftp));
        Assert.False(action.ExecuteAsync(Invocation("""{ "field": "file", "required": true }""", null), default).Result.Ok);
        var done = action.ExecuteAsync(Invocation("""{ "field": "file" }""", null), default).Result;
        Assert.True(done.Ok);
        Assert.Equal("", done.Returned!["remotePath"]);
        Assert.Empty(ftp.Sent);
    }

    [Fact]
    public void FileFtp_AServerThatFails_GivesTheNamedRefusal_NotAnError()
    {
        var log = new Kept();
        var action = new FtpUploadAction(new Guard(), Scopes(new Ftp(fail: true)), log);
        var failed = action.ExecuteAsync(Invocation("""{ "field": "file", "failed": { "en": "Not sent.", "fa": "ارسال نشد." } }""", [File("file", "doc.pdf", 7)], ("folder", "F")), default).Result;
        Assert.False(failed.Ok);
        Assert.Contains("Not sent.", failed.FormError!.ToString());
        Assert.NotNull(log.Fault);   // the reason stands in the log
    }

    private sealed class Kept : ILogger<FtpUploadAction>
    {
        public Exception? Fault { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? fault, Func<TState, Exception?, string> text) => Fault = fault;
    }

    [Fact]
    public void FileFtp_ChecksTheSettings()
    {
        var action = new FtpUploadAction(new Guard(), Scopes());
        Assert.Empty(action.ValidateParameters((JsonObject)JsonNode.Parse("""{ "field": "file", "required": true, "failed": { "en": "x", "fa": "y" } }""")!));
        Assert.NotEmpty(action.ValidateParameters((JsonObject)JsonNode.Parse("{}")!));
        Assert.NotEmpty(action.ValidateParameters((JsonObject)JsonNode.Parse("""{ "field": "file", "host": "ftp.example" }""")!));
    }
}
