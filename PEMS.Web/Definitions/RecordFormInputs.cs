using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1302 (A13 rest, for E2 IB5): the two inputs of a model's derived form that are not plain values.
// - A file field: the posted file of its form field is stored by file.upload (the upload guard, the field's profile and limit, the model's folder; RecordFiles.UploadParameters) before the
//   write, and the field takes the stored key. An edit without a new file keeps the old key.
// - A reference field (A8): a value set or changed points to an owner row the user may edit (the owner's edit permission and, for a model, its row access), so a preset owner from the
//   query (?owner=m.x/5, the form pre-fills the field of the same name) cannot attach a record to a row the user may not change.
public static class RecordFormInputs
{
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    /// <summary>The upload parameters of a file field whose file comes in <paramref name="formField"/>; required only while creating (an edit keeps the stored file).</summary>
    public static JsonObject UploadParameters(RecordType type, RecordField field, string formField, bool update)
    {
        var node = new JsonObject { ["slug"] = formField, ["required"] = field.Required && !update };
        if (field.Profile is { } profile) node["profile"] = profile;
        if (field.MaxFileMb is { } mb) node["maxFileMb"] = mb;
        var (module, model) = RecordSql.IsModelKey(type.Key, out var m, out var x) ? (m, x) : (type.Key, type.Key);
        return RecordFiles.UploadParameters(module, model, node);
    }

    /// <summary>
    /// Stores the posted files of the mapped file fields of a model and gives the invocation with their keys in place (an edit without a file leaves the field out, so the row keeps it);
    /// the refusal of the upload otherwise.
    /// </summary>
    public static async Task<(ActionOutcome? Refusal, ActionInvocation Invocation)> StoreFilesAsync(IServiceProvider services, RecordType type, ActionInvocation invocation, bool update, CancellationToken ct)
    {
        if (!type.IsModel || invocation.Parameters?["map"] is not JsonObject map) return (null, invocation);
        var files = map.Where(m => type.Field(EntityJson.Str(m.Value)) is { Type: RecordFiles.FileType }).ToList();
        if (files.Count == 0) return (null, invocation);
        var upload = services.GetServices<IActionHandler>().First(h => h.Key == FileUploadAction.HandlerKey);
        var values = new Dictionary<string, string?>(invocation.Values, StringComparer.Ordinal);
        foreach (var (formField, target) in files)
        {
            var field = type.Field(EntityJson.Str(target))!;
            var stored = await upload.ExecuteAsync(invocation with { Parameters = UploadParameters(type, field, formField, update) }, ct);
            if (!stored.Ok) return (stored, invocation);
            if (stored.Returned?.GetValueOrDefault("key") is { Length: > 0 } key) values[formField] = key;
            else if (update) values.Remove(formField);
            else values[formField] = null;
        }
        return (null, invocation with { Values = values });
    }

    /// <summary>
    /// The refusal of a reference value whose owner row the user may not edit (or that is gone): every reference field of <paramref name="row"/> set to a new value, on its form field.
    /// </summary>
    public static async Task<ActionOutcome?> CheckOwnersAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject? parameters, IReadOnlyDictionary<string, object?> row,
        IReadOnlyDictionary<string, object?>? current, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        foreach (var field in type.Fields.Where(f => f.Type == ModelReferences.Type))
        {
            if (row.GetValueOrDefault(field.Name) is not string text || Equals(text, current?.GetValueOrDefault(field.Name)) || ModelReferences.Parse(text) is not { } owner) continue;
            if (await MayEditAsync(services, db, owner, roles, userName, ct)) continue;
            var refusal = Msg("You may not attach this to that record.", "اجازه‌ی پیوست کردن به آن رکورد را ندارید.");
            var formField = (parameters?["map"] as JsonObject ?? []).FirstOrDefault(m => EntityJson.Str(m.Value) == field.Name).Key;
            return formField is null ? ActionOutcome.Refused(refusal) : ActionOutcome.Refused(formField, refusal);
        }
        return null;
    }

    /// <summary>Whether the user may edit the owner row: a model by its edit permission, the row and its row access; a platform entity by its edit permission.</summary>
    public static async Task<bool> MayEditAsync(IServiceProvider services, PEMSDbContext db, ReferenceValue owner, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        if (RecordEntityLookups.EntityName(owner.Target) is { } entityName)
            return services.GetRequiredService<EntityCatalog>().Get(entityName) is { } entity && await EntityAccess.CanWriteAsync(services, entity, entity.EditPermission, roles, ct);
        return await services.GetRequiredService<RecordTypeRegistry>().GetAsync(owner.Target, ct) is { } target
            && await RecordAccess.CanWriteAsync(services, target, target.EditPermission, roles, ct)
            && await RecordFields.RowAsync(db, target, owner.Id, ct) is not null
            && await RecordRowAccess.CanSeeAsync(db, target, owner.Id, roles, userName, ct);
    }
}
