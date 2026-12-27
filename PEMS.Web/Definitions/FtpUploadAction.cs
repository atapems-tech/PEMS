using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary><c>file.ftp</c>, sends one uploaded file to the FTP server the platform is configured with (<c>IFtpUploadService</c>, the <c>Ftp</c> settings) and
/// returns <c>remotePath</c> and <c>fileName</c>, so a following step of <c>action.steps</c> can keep the path on a record.</summary>
public sealed class FtpUploadAction(IUploadGuard guard, IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler
{
    public const string HandlerKey = "file.ftp";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:file.ftp");

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(parameters, Allowed, "", "a setting of file.ftp");
        if (Str(parameters?["field"]) is not { Length: > 0 }) errors.Required("/field", "field is the form field the file comes in.");
        if (parameters?["profile"] is { } profile && (Str(profile) is not { } name || !FileUploadAction.ProfileNames.Contains(name, StringComparer.Ordinal)))
            errors.Add(new("/profile", "unknown-profile", "Def_Err_Type", $"profile is one of: {string.Join(", ", FileUploadAction.ProfileNames)}."));
        errors.ExpectRange(parameters?["maxFileMb"], 1, 500, "/maxFileMb", "maxFileMb is a whole number from 1 to 500.");
        errors.Expect(parameters?["required"], IsYesNo, "/required", "required is true or false.");
        if (parameters?["failed"] is { } failed) DataSourceDefinitionKind.CheckLabel(failed, "/failed", errors);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var field = Str(p?["field"]);
        if (field is null) return ActionOutcome.NotSetUp;
        var profile = Enum.TryParse<UploadProfile>(Str(p?["profile"]), ignoreCase: true, out var chosen) ? chosen : UploadProfile.Attachment;
        var none = new Dictionary<string, string?> { ["remotePath"] = "", ["fileName"] = "" };
        var (file, name, answer) = await FileUploadAction.TakeAsync(guard, invocation, field, profile, none, ct);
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
            return ActionOutcome.Refused(Worded(p?["failed"], "file.ftpUploadFailed"));
        }
    }
}
