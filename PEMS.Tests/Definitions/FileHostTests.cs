using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>6b: the file source of a definition (provider operation-file, GET /x/{key}) names a read operation; the answer is a file or an object, the operation keeps its permission, the route table knows the host.</summary>
public class FileHostTests
{
    private static readonly OperationCatalog Operations = OperationCatalog.Scan(typeof(PemsOperationAttribute).Assembly);

    // SCRUM-1325: the barcode operations are module code of the home (PEMS.Web.Functions.Barcode.Barcodes); the test runs them over a stub barcode store and renderer.
    private sealed class Store : IBarcodeService
    {
        public Task<(BarcodeIdentityDto Barcode, bool WasExisting)> GenerateAsync(string targetType, int targetId, string symbology, int? createdById) => throw new NotSupportedException();
        public Task<BulkGenerateResultDto> BulkGenerateAsync(string targetType, List<int> targetIds, string symbology, int? createdById) => throw new NotSupportedException();
        public Task<BarcodeIdentityDto?> GetByIdAsync(int barcodeIdentityId)
            => Task.FromResult<BarcodeIdentityDto?>(new BarcodeIdentityDto { BarcodeIdentityId = barcodeIdentityId, Code = "x", Symbology = "Code128", TargetType = "Equipment", TargetId = 1, Status = "Active" });
        public Task<BarcodeIdentityDto?> GetActiveByTargetAsync(string targetType, int targetId) => Task.FromResult<BarcodeIdentityDto?>(null);
        public Task<List<BarcodeIdentityDto>> GetHistoryByTargetAsync(string targetType, int targetId) => throw new NotSupportedException();
        public Task<BarcodeResolutionResultDto> ResolveAsync(string code) => Task.FromResult(new BarcodeResolutionResultDto { Success = false, ErrorCode = "NOT_FOUND", ErrorMessage = code });
        public Task<(bool Success, string? Error)> RecordPrintAsync(int barcodeIdentityId) => throw new NotSupportedException();
        public Task<(bool Success, string? Error)> DisableAsync(int barcodeIdentityId, string? reason, int? disabledById) => throw new NotSupportedException();
        public Task<(bool Success, string? Error)> RevokeAsync(int barcodeIdentityId, string? reason, int? revokedById) => throw new NotSupportedException();
        public Task<(BarcodeIdentityDto? NewBarcode, string? Error)> ReplaceAsync(int oldBarcodeIdentityId, string symbology, int? createdById) => throw new NotSupportedException();
    }

    private sealed class Renderer : IBarcodeRenderingService
    {
        public string RenderSvg(string code, string symbology, int moduleSizePx = 3) => "abc";
        public byte[] RenderPng(string code, string symbology, int widthPx = 400) => throw new NotSupportedException();
    }

    private sealed class Access(bool allowed) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allowed);
    }

    private static OperationReader Reader(bool allowed)
        => new(new ServiceCollection().AddSingleton(new PEMS.Web.Functions.Barcode.Barcodes(new Store(), new Renderer(), null!)).AddSingleton<IDefinitionAccess>(new Access(allowed)).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), Operations);

    private static Dictionary<string, string?> Parameters(string action, string args) => new() { ["model"] = "Barcode", ["action"] = action, ["args"] = args };

    [Fact]
    public async Task A_file_operation_answers_its_bytes_and_a_json_operation_its_object()
    {
        var file = await Reader(true).InvokeAsync(Parameters("Svg", """{"id":"param:id"}"""), "en", ["Viewer"], "u", default, new Dictionary<string, string?> { ["id"] = "7" });
        Assert.True(file.Allowed);
        var answer = Assert.IsType<BarcodeFileResult>(file.Answer);
        Assert.Equal("image/svg+xml", answer.ContentType);
        Assert.Equal(3, answer.Bytes.Length);

        var json = await Reader(true).InvokeAsync(Parameters("ResolveJson", """{"code":"param:code"}"""), "en", ["Viewer"], "u", default, new Dictionary<string, string?> { ["code"] = "ABC" });
        Assert.NotNull(json.Answer);
    }

    [Fact]
    public async Task The_operation_permission_decides_and_a_missing_argument_calls_nothing()
    {
        var refused = await Reader(false).InvokeAsync(Parameters("Svg", """{"id":"param:id"}"""), "en", ["Viewer"], "u", default, new Dictionary<string, string?> { ["id"] = "7" });
        Assert.False(refused.Allowed);

        var none = await Reader(true).InvokeAsync(Parameters("Svg", """{"id":"param:id"}"""), "en", ["Viewer"], "u", default, new Dictionary<string, string?>());
        Assert.True(none.NoInput);
        Assert.Null(none.Answer);
    }

    [Fact]
    public void The_provider_checks_the_operation_and_the_disposition_and_the_route_table_accepts_the_host()
    {
        var provider = new OperationFileProvider(Reader(true));
        Assert.Equal("operation-file", provider.Key);
        Assert.Empty(provider.ValidateParameters(JsonNode.Parse("""{"model":"Barcode","action":"Svg","args":{"id":"param:id"},"disposition":"inline"}""")!.AsObject()));
        Assert.NotEmpty(provider.ValidateParameters(JsonNode.Parse("""{"model":"Barcode","action":"Svg","args":{"id":"param:id"},"disposition":"sideways"}""")!.AsObject()));
        Assert.NotEmpty(provider.ValidateParameters(JsonNode.Parse("""{"model":"Barcode","action":"Nope"}""")!.AsObject()));
        Assert.Contains("/x/", RouteDefinitionKind.HostPrefixes);
    }

    [Fact]
    public void The_barcode_operations_keep_the_permissions_of_the_old_controller()
    {
        Assert.Equal("Barcode.View", Operations.Get("Barcode", "Svg")!.Permission);
        Assert.Equal("Barcode.Create", Operations.Get("Barcode", "Print")!.Permission);
        Assert.Equal("Barcode.Approve", Operations.Get("Barcode", "BulkGenerate")!.Permission);
        Assert.Equal("Barcode.Delete", Operations.Get("Barcode", "Revoke")!.Permission);
    }
}
