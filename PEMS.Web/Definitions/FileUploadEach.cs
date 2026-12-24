using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Uploads;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1374 (batch B10): file.upload-each (a step): stores every file of a form field that takes more than one, and runs the same steps for each stored file:
//   { "as": "files", "handler": "file.upload-each", "parameters": {
//       "field": "files", "profile": "attachment", "folder": "scans", "maxFileMb": 50, "maxFiles": 50, "required": true,
//       "steps": [ { "as": "row", "handler": "record.create", "parameters": { ... }, "values": { "path": "field:key", "name": "field:fileName" } }, ... ] } }
// Every file is checked and stored as file.upload does it. The steps are those of action.steps: they read the posted values and key, fileName, size, contentType, extension and hash of the
// stored file (a posted value of these names is never used), and run in the transaction of the calling action, so one refused file refuses all of them. The step returns count.
public sealed class FileUploadEachStep(IUploadGuard guard, IServiceScopeFactory scopes, IServiceProvider? services) : IActionHandler, IStepResultKeys, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "file.upload-each";
    public const int DefaultFiles = 50, MaxFiles = 200;
    private static readonly string[] Own = ["steps", "maxFiles"];
    private readonly FileUploadAction _one = new(guard, scopes);

    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    public IReadOnlyCollection<string>? ReturnedKeys(JsonObject? parameters) => ["count"];

    private static JsonObject Upload(JsonObject? parameters) => new((parameters ?? []).Where(p => !Own.Contains(p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
    private static JsonObject Steps(JsonObject? parameters) => new() { ["steps"] = parameters?["steps"]?.DeepClone(), ["transaction"] = false };   // the transaction is the caller's

    /// <summary>The runner of the steps; null in a check that has no handlers to ask.</summary>
    private StepsAction? Runner => services is null ? null : new StepsAction(services, null!);

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = _one.ValidateParameters(Upload(parameters)).ToList();
        if (parameters?["steps"] is not JsonArray { Count: > 0 }) errors.Add(new("/steps", "required", "Def_Err_Required", "steps is the list of steps that run for each file."));
        else if (Runner is { } runner) errors.AddRange(runner.ValidateParameters(Steps(parameters)));
        if (parameters?["maxFiles"] is { } max && !(max is JsonValue v && v.TryGetValue<int>(out var most) && most is >= 1 and <= MaxFiles)) errors.Add(new("/maxFiles", "range", "Def_Err_Range", $"maxFiles is a whole number from 1 to {MaxFiles}."));
        return errors;
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct) => Runner is not { } runner || await runner.MayAsync(invocation with { Parameters = Steps(invocation.Parameters) }, ct);

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var p = invocation.Parameters;
        if (Runner is not { } runner) return ActionOutcome.Refused(TranslatableText.Of(("en", "The action is not set up."), ("fa", "کنش درست تنظیم نشده است.")));
        var field = EntityJson.Str(p?["field"]) ?? "";
        var files = invocation.Files?.Where(f => f.Field == field).ToList() ?? [];
        var most = p?["maxFiles"] is JsonValue v && v.TryGetValue<int>(out var number) ? number : DefaultFiles;
        if (files.Count > most) return ActionOutcome.Refused(field, TranslatableText.Of(("en", $"Choose at most {most} files at a time."), ("fa", $"در هر بار حداکثر {most} فایل انتخاب کنید.")));
        if (files.Count == 0 && await _one.ExecuteAsync(invocation with { Parameters = Upload(p), Files = [] }, ct) is { Ok: false } none) return none;   // required
        foreach (var file in files)
        {
            var stored = await _one.ExecuteAsync(invocation with { Parameters = Upload(p), Files = [file] }, ct);
            if (!stored.Ok) return stored;
            var values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal);
            foreach (var (name, value) in stored.Returned!) values[name] = value;
            var done = await runner.ExecuteAsync(invocation with { Parameters = Steps(p), Values = values, Files = null }, ct);
            if (!done.Ok) return done;
        }
        return ActionOutcome.Done(returned: new Dictionary<string, string?>(StringComparer.Ordinal) { ["count"] = files.Count.ToString(CultureInfo.InvariantCulture) });
    }
}
