using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;
using QuestPDF.Infrastructure;

namespace PEMS.Web.Definitions;

/// <summary><c>file.download</c>: a stored file for the user to download, by the key the upload gave. Parameters: <c>field</c> (the posted value that holds the
/// key, default <c>key</c>), <c>prefix</c> (the logical folder the key must be in, for example <c>docs/comments</c>: a key outside it is refused, so a
/// definition can only serve the files of the folder it names), <c>fileName</c> (optional name shown to the user; default the stored name), <c>maxMb</c>
/// (default 50). With <c>model</c> in place of <c>prefix</c> it is the file a record of that model holds, for who reads the record
/// (<see cref="RecordFiles.KeyAsync"/>).</summary>
public sealed class FileDownloadAction(IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler
{
    public const string HandlerKey = "file.download";
    public bool OnlyReads => true;
    public const int DefaultMaxMb = 50;
    private static readonly Regex Prefix = new("^[a-z0-9][a-z0-9/_-]{0,60}$", RegexOptions.Compiled);

    /// <summary>A key is served only inside the folder the definition names: it starts with <c>prefix/</c> and has no way out of it.</summary>
    public static bool KeyAllowed(string prefix, string? key)
        => !string.IsNullOrWhiteSpace(key) && key.StartsWith(prefix + "/", StringComparison.Ordinal) && !key.Contains("..", StringComparison.Ordinal)
           && !key.Contains('\\') && !key.Contains(':') && !key.StartsWith('/');

    /// <summary>Whether the parameters of a <c>file.download</c> action declare <c>inline: true</c>.</summary>
    public static bool IsInline(JsonObject? parameters) => On(parameters?["inline"]);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["field"] is { } f && !(Str(f) is { } fs && FileUploadAction.FieldName.IsMatch(fs)))
            errors.Add(new("/field", "invalid-field", "Def_Err_Type", "field is the name of the posted value that holds the file key."));
        if (parameters?["model"] is { } model)
        {
            if (!RecordSql.IsModelKey(Str(model), out _, out _))
                errors.WrongType("/model", "model is the address of the model (m.x) whose record holds the file.");
            if (parameters["prefix"] is not null || parameters["authorizeBy"] is not null)
                errors.WrongType("/model", "The record of the model decides who opens its file, so prefix and authorizeBy do not stand beside model.");
        }
        else if (Str(parameters?["prefix"]) is not { } prefix || !Prefix.IsMatch(prefix) || prefix.Contains("//", StringComparison.Ordinal))
            errors.Required("/prefix", "prefix is the logical folder the files are in (lower-case letters, digits, / _ -).");
        if (parameters?["authorizeBy"] is { } by)
        {
            if (by is not JsonObject auth) errors.WrongType("/authorizeBy", "authorizeBy is { dataSource, filter }.");
            else
            {
                if (string.IsNullOrWhiteSpace(Str(auth["dataSource"])))
                    errors.Required("/authorizeBy/dataSource", "dataSource is the key of the grid data source of the record that owns the file.");
                if (Str(auth["filter"]) is not { } filter || !FileUploadAction.FieldName.IsMatch(filter))
                    errors.Required("/authorizeBy/filter", "filter is the field of the data source that holds the file key.");
            }
        }
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        var (prefix, model) = (Str(p?["prefix"]), Str(p?["model"]));
        if (prefix is null && model is null) return ActionOutcome.NotSetUp;
        var field = Str(p?["field"]) ?? "key";
        var key = invocation.Values.GetValueOrDefault(field);
        if (model is null && !KeyAllowed(prefix!, key)) return ActionOutcome.Refused(field, EngineText("file.fileCannotDownloadedHere"));

        using var scope = ActionScope.Open(scopes);
        if (model is not null)
        {
            key = await RecordFiles.KeyAsync(scope.ServiceProvider, model, key, invocation, ct);
            if (key is null) return ActionOutcome.Refused(field, EngineText("file.fileCannotDownloadedHere"));
        }
        else if (p?["authorizeBy"] is JsonObject authorize)
        {
            var data = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
            var query = new List<KeyValuePair<string, string?>>
            {
                new("f." + Str(authorize["filter"]), "eq:" + key), new("page", "1"), new("pageSize", "1"),
            };
            var owner = await data.QueryAsync(Str(authorize["dataSource"])!, query, invocation.Culture, invocation.Roles, invocation.UserName, ct: ct);
            // not found, not allowed or no record of this user's view owns the file: the same answer, so nothing is revealed
            if (owner.Status != DataStatus.Ok || (owner.Items?.Count ?? 0) == 0)   
                return ActionOutcome.Refused(field, EngineText("file.fileCannotDownloadedHere"));
        }
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
        if (!await storage.ExistsAsync(key!)) return ActionOutcome.Refused(field, EngineText("file.fileNotFound"));

        var limit = (WholeNumber(p?["maxMb"]) ?? DefaultMaxMb) * 1024L * 1024L;
        await using var stream = await storage.OpenReadAsync(key!);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        if (buffer.Length > limit)
            return ActionOutcome.Refused(field, EngineText("file.fileTooLargeDownloadHere"));

        var name = UploadPolicy.SafeFileName(invocation.Values.GetValueOrDefault("fileName") ?? Path.GetFileName(key!));
        return ActionOutcome.Download(new FileResult(buffer.ToArray(), name, UploadPolicy.ContentTypeFor(name), IsInline(p)));
    }
}
