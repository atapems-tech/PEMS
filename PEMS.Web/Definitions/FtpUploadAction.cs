using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2d): <c>file.ftp</c>, sends one uploaded file to the FTP server the platform is configured with (<c>IFtpUploadService</c>, the <c>Ftp</c> settings) and returns <c>remotePath</c>
/// and <c>fileName</c>, so a following step of <c>action.steps</c> can keep the path on a record. Parameters: <c>field</c> (the form field of the file), <c>profile</c> (default attachment) and
/// <c>maxFileMb</c> (as file.upload: the same upload checks run first), <c>required</c>, <c>failed</c> (the fa/en refusal when the server is not set up or refuses; the file is not kept in PEMS).
/// The remote folder is the step value <c>folder</c> (a step before it makes it, for example a record.number into a folder field). No file and not required: nothing is sent, <c>remotePath</c> is empty.
/// </summary>
public sealed class FtpUploadAction(IUploadGuard guard, IServiceScopeFactory scopes) : IActionHandler
{
    public const string HandlerKey = "file.ftp";
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:file.ftp");

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        errors.ExpectKnown(parameters, Allowed, "", "a setting of file.ftp");
        if (EntityJson.Str(parameters?["field"]) is not { Length: > 0 }) errors.Required("/field", "field is the form field the file comes in.");
        if (parameters?["profile"] is { } profile && (EntityJson.Str(profile) is not { } name || !FileUploadAction.ProfileNames.Contains(name, StringComparer.Ordinal)))
            errors.Add(new("/profile", "unknown-profile", "Def_Err_Type", $"profile is one of: {string.Join(", ", FileUploadAction.ProfileNames)}."));
        errors.ExpectRange(parameters?["maxFileMb"], 1, 500, "/maxFileMb", "maxFileMb is a whole number from 1 to 500.");
        errors.Expect(parameters?["required"], IsYesNo, "/required", "required is true or false.");
        if (parameters?["failed"] is { } failed) DataSourceDefinitionKind.CheckLabel(failed, "/failed", errors);
        return errors;
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var field = EntityJson.Str(p?["field"]);
        if (field is null) return RecordRefusals.NotSetUp();
        var profile = Enum.TryParse<UploadProfile>(EntityJson.Str(p?["profile"]), ignoreCase: true, out var chosen) ? chosen : UploadProfile.Attachment;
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
            var failed = p?["failed"] as JsonObject;
            return ActionOutcome.Refused(Msg(EntityJson.Str(failed?["en"]) ?? "The upload to the FTP server failed.", EntityJson.Str(failed?["fa"]) ?? "آپلود روی FTP ناموفق بود."));
        }
    }
}
