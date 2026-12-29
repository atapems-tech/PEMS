using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The operations of the test: one answers a file, one an object.</summary>
public interface IFileHostSample
{
    [PemsOperation("FileHostTest", "Picture", "Sample.View")]
    Task<FileHostSample.Answer> PictureAsync(int id);

    [PemsOperation("FileHostTest", "Found", "Sample.View")]
    Task<object> FoundAsync(string code);
}

public sealed class FileHostSample : IFileHostSample
{
    public sealed record Answer(bool Success, string? Error, byte[] Bytes, string FileName, string ContentType);

    public Task<Answer> PictureAsync(int id) => Task.FromResult(new Answer(true, null, "abc"u8.ToArray(), id + ".svg", "image/svg+xml"));

    public Task<object> FoundAsync(string code) => Task.FromResult<object>(new { success = false, code });
}

/// <summary>A read operation called by a definition: the answer is a file or an object, the operation keeps its permission.</summary>
public class FileHostTests
{
    private static readonly OperationCatalog Operations = OperationCatalog.Scan(typeof(FileHostTests).Assembly);

    private sealed class Access(bool allowed) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allowed);
    }

    private static OperationReader Reader(bool allowed)
        => new(new ServiceCollection().AddSingleton<IFileHostSample>(new FileHostSample()).AddSingleton<IDefinitionAccess>(new Access(allowed)).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), Operations);

    private static Dictionary<string, string?> Parameters(string action, string args) => new() { ["service"] = "FileHostTest", ["action"] = action, ["args"] = args };

    [Fact]
    public async Task A_file_operation_answers_its_bytes_and_a_json_operation_its_object()
    {
        var file = await Reader(true).InvokeAsync(Parameters("Picture", """{"id":"param:id"}"""), "en", ["Viewer"], "u", default, new Dictionary<string, string?> { ["id"] = "7" });
        Assert.True(file.Allowed);
        var answer = Assert.IsType<FileHostSample.Answer>(file.Answer);
        Assert.Equal("image/svg+xml", answer.ContentType);
        Assert.Equal(3, answer.Bytes.Length);

        var json = await Reader(true).InvokeAsync(Parameters("Found", """{"code":"param:code"}"""), "en", ["Viewer"], "u", default, new Dictionary<string, string?> { ["code"] = "ABC" });
        Assert.NotNull(json.Answer);
    }

    [Fact]
    public async Task The_operation_permission_decides_and_a_missing_argument_calls_nothing()
    {
        var refused = await Reader(false).InvokeAsync(Parameters("Picture", """{"id":"param:id"}"""), "en", ["Viewer"], "u", default, new Dictionary<string, string?> { ["id"] = "7" });
        Assert.False(refused.Allowed);

        var none = await Reader(true).InvokeAsync(Parameters("Picture", """{"id":"param:id"}"""), "en", ["Viewer"], "u", default, new Dictionary<string, string?>());
        Assert.True(none.NoInput);
        Assert.Null(none.Answer);
    }
}
