using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary><c>file.ftp</c>, sends one uploaded file to the FTP server the platform is configured with (<c>IFtpUploadService</c>, the <c>Ftp</c> settings) and
/// returns <c>remotePath</c> and <c>fileName</c>, so a following step of <c>action.steps</c> can keep the path on a record.</summary>
public sealed class FtpUploadAction(IUploadGuard guard, IServiceScopeFactory scopes, ILogger<FtpUploadAction>? log = null)
    : DefinitionHandler(HandlerKey), IActionHandler
{
    public const string HandlerKey = "file.ftp";

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (Str(parameters?["field"]) is not { Length: > 0 }) errors.Required("/field", "field is the form field the file comes in.");
        if (parameters?["failed"] is { } failed) DataSourceDefinitionPart.CheckLabel(failed, "/failed", errors);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var field = Str(p?["field"]);
        if (field is null) return ActionOutcome.NotSetUp;
        var none = new Dictionary<string, string?> { ["remotePath"] = "", ["fileName"] = "" };
        var (file, name, answer) = await FileUploadAction.TakeAsync(guard, invocation, field, UploadProfile.Attachment, none, ct);
        if (file is null) return answer!;
        var folder = invocation.Values.GetValueOrDefault("folder") ?? "";
        try
        {
            using var scope = ActionScope.Open(scopes);
            await using var stream = file.Open();
            var remotePath = await scope.ServiceProvider.GetRequiredService<IFtpUploadService>().UploadAsync(stream, name, folder);
            return ActionOutcome.Done(returned: new Dictionary<string, string?> { ["remotePath"] = remotePath, ["fileName"] = name });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.LogError(ex, "The file was not sent to the FTP server.");
            return ActionOutcome.Refused(Worded(p?["failed"], "file.ftpUploadFailed"));
        }
    }
}
