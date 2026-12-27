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

/// <summary>
/// <c>file.download</c>: a stored file for the user to download, by the key the upload gave (SCRUM-615). Parameters: <c>field</c> (the posted value that holds the key, default <c>key</c>), <c>prefix</c> (the logical folder the key must
/// be in, for example <c>docs/comments</c>: a key outside it is refused, so a definition can only serve the files of the folder it names), <c>fileName</c> (optional name shown to the user; default the stored name), <c>maxMb</c> (default 50).
/// The action's own permission and roles decide who may run it. <c>authorizeBy</c> (SCRUM-801) is the record-level decision: <c>{ "dataSource": "key", "filter": "fileKey" }</c> reads the grid data source of the owning record, filtered by the file key (<c>f.fileKey=eq:key</c>),
/// with the rights of the user (its permission and row-level rules); the file is served only when that read returns a record, so a user who may not read the record that owns the file gets nothing.
/// SCRUM-1296: <c>inline</c> (true or false, default false) marks the produced file as one that may be shown in the page; only such an action runs on the GET route <c>GET /a/{key}</c>
/// (<see cref="PEMS.Web.Controllers.ActionHostController.Show"/>). The POST hosts ignore the mark, so <c>POST /a/{key}</c> stays an attachment.
/// </summary>
public sealed class FileDownloadAction(IServiceScopeFactory scopes) : DefinitionHandler(HandlerKey), IActionHandler
{
    public const string HandlerKey = "file.download";
    public const int DefaultMaxMb = 50;
    private static readonly Regex Prefix = new("^[a-z0-9][a-z0-9/_-]{0,60}$", RegexOptions.Compiled);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action:file.download");

    /// <summary>A key is served only inside the folder the definition names: it starts with <c>prefix/</c> and has no way out of it.</summary>
    public static bool KeyAllowed(string prefix, string? key)
        => !string.IsNullOrWhiteSpace(key) && key.StartsWith(prefix + "/", StringComparison.Ordinal) && !key.Contains("..", StringComparison.Ordinal)
           && !key.Contains('\\') && !key.Contains(':') && !key.StartsWith('/');

    /// <summary>SCRUM-1296: whether the parameters of a <c>file.download</c> action declare <c>inline: true</c>.</summary>
    public static bool IsInline(JsonObject? parameters) => On(parameters?["inline"]);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(parameters, Allowed, "", "a setting of file.download");
        if (parameters is not null && parameters.ContainsKey("inline") && !(parameters["inline"] is JsonValue iv && iv.TryGetValue<bool>(out _)))
            errors.WrongType("/inline", "inline is true or false.");
        if (parameters?["field"] is { } f && !(Str(f) is { } fs && FileUploadAction.FieldName.IsMatch(fs)))
            errors.Add(new("/field", "invalid-field", "Def_Err_Type", "field is the name of the posted value that holds the file key."));
        if (Str(parameters?["prefix"]) is not { } prefix || !Prefix.IsMatch(prefix) || prefix.Contains("//", StringComparison.Ordinal))
            errors.Required("/prefix", "prefix is the logical folder the files are in (lower-case letters, digits, / _ -).");
        if (parameters?["fileName"] is { } n && !(Str(n) is { } ns && ns.Length is >= 1 and <= 120))
            errors.Add(new("/fileName", "invalid-name", "Def_Err_Type", "fileName is a name of 1 to 120 characters."));
        errors.ExpectRange(parameters?["maxMb"], 1, 500, "/maxMb", "maxMb is a whole number from 1 to 500.");
        if (parameters?["authorizeBy"] is { } by)
        {
            if (by is not JsonObject auth) errors.WrongType("/authorizeBy", "authorizeBy is { dataSource, filter }.");
            else
            {
                errors.ExpectOnly(auth, CatalogInputs.Of("action:file.download.authorizeBy"), "/authorizeBy", "a property of authorizeBy");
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
        if (Str(p?["prefix"]) is not { } prefix) return ActionOutcome.NotSetUp;
        var field = Str(p?["field"]) ?? "key";
        var key = invocation.Values.GetValueOrDefault(field);
        if (!KeyAllowed(prefix, key)) return ActionOutcome.Refused(field, Msg("This file cannot be downloaded here.", "این فایل از اینجا قابل دریافت نیست."));

        using var scope = ActionScope.Open(scopes);
        if (p?["authorizeBy"] is JsonObject authorize)
        {
            var data = scope.ServiceProvider.GetRequiredService<DataSourceExecutor>();
            var query = new List<KeyValuePair<string, string?>>
            {
                new("f." + Str(authorize["filter"]), "eq:" + key), new("page", "1"), new("pageSize", "1"),
            };
            var owner = await data.QueryAsync(Str(authorize["dataSource"])!, query, invocation.Culture, invocation.Roles, invocation.UserName, ct: ct);
            // not found, not allowed or no record of this user's view owns the file: the same answer, so nothing is revealed
            if (owner.Status != DataStatus.Ok || (owner.Items?.Count ?? 0) == 0)   
                return ActionOutcome.Refused(field, Msg("This file cannot be downloaded here.", "این فایل از اینجا قابل دریافت نیست."));
        }
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
        if (!await storage.ExistsAsync(key!)) return ActionOutcome.Refused(field, Msg("The file was not found.", "فایل پیدا نشد."));

        var limit = (WholeNumber(p?["maxMb"]) ?? DefaultMaxMb) * 1024L * 1024L;
        await using var stream = await storage.OpenReadAsync(key!);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        if (buffer.Length > limit) return ActionOutcome.Refused(field, Msg("The file is too large to download here.", "حجم فایل برای دریافت از اینجا بیش از حد است."));

        var name = UploadPolicy.SafeFileName(Str(p?["fileName"]) ?? invocation.Values.GetValueOrDefault("fileName") ?? Path.GetFileName(key!));
        return ActionOutcome.Download(new FileResult(buffer.ToArray(), name, UploadPolicy.ContentTypeFor(name), IsInline(p)));
    }
}
