using System.Text.Json.Nodes;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// The input of a model's derived form that is no plain value: a file field. An edit without a new file keeps the old key.
public static class RecordFormInputs
{
    /// <summary>The upload parameters of a file field whose file comes in <paramref name="formField"/>; required only while creating (an edit keeps the stored
    /// file).</summary>
    public static JsonObject UploadParameters(RecordModel type, RecordField field, string formField, bool update)
    {
        var node = new JsonObject { ["slug"] = formField, ["required"] = field.Required && !update };
        if (field.Profile is { } profile) node["profile"] = profile;
        if (field.MaxFileMb is { } mb) node["maxFileMb"] = mb;
        var (module, model) = RecordSql.IsModelKey(type.Key, out var m, out var x) ? (m, x) : (type.Key, type.Key);
        return RecordFiles.UploadParameters(module, model, node);
    }

    /// <summary>Stores the posted files of the mapped file fields of a model and gives the invocation with their keys in place (an edit without a file leaves
    /// the field out, so the row keeps it); the refusal of the upload otherwise.</summary>
    public static async Task<(ActionOutcome? Refusal, ActionInvocation Invocation)> StoreFilesAsync(IServiceProvider services, RecordModel type,
        ActionInvocation invocation, bool update, CancellationToken ct)
    {
        if (invocation.Parameters?["map"] is not JsonObject map) return (null, invocation);
        var files = map.Where(m => type.Field(Str(m.Value)) is { Type: RecordFiles.FileType }).ToList();
        if (files.Count == 0) return (null, invocation);
        var upload = services.GetServices<IActionHandler>().First(h => h.Key == FileUploadAction.HandlerKey);
        var values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal);
        foreach (var (formField, target) in files)
        {
            var field = type.Field(Str(target))!;
            var stored = await upload.ExecuteAsync(invocation with { Parameters = UploadParameters(type, field, formField, update) }, ct);
            if (!stored.Ok) return (stored, invocation);
            if (stored.Returned?.GetValueOrDefault("key") is { Length: > 0 } key) values[formField] = key;
            else if (update) values.Remove(formField);
            else values[formField] = null;
        }
        return (null, invocation with { Values = values });
    }
}
