using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>Loads the current values of one row for an edit form: the form's action names the entity and maps form fields to properties; the values come back by form field name.</summary>
public sealed class EntityRecordLoader(IServiceScopeFactory scopes, EntityCatalog catalog, OperationReader? operations = null, RecordFormLoader? recordForms = null)
{
    /// <summary>Null when the row does not exist or the user may not read it (SCRUM-1154: also a row outside the entity's row scope for <paramref name="userName"/>).</summary>
    public async Task<IReadOnlyDictionary<string, string?>?> LoadAsync(JsonObject? actionParameters, string id, IReadOnlyCollection<string> roles, CancellationToken ct, string? userName = null)
    {
        // an operation-backed action (operation.invoke) names its source in "load": { entity, map, defaults } (SCRUM-645); an entity action names it at the top
        var source = actionParameters?["load"] as JsonObject ?? actionParameters;
        if (source?["operation"] is JsonObject operation && operations is not null) return await ReadAsync(operations, operation, id, roles, ct);
        // SCRUM-34: a record type of a module (ADR-0017) is loaded by the record engine with the same map
        if (EntityJson.Str(source?["recordType"]) is not null) return recordForms is null ? null : await recordForms.LoadAsync(source!, id, roles, ct);
        var entity = catalog.Get(EntityJson.Str(source?["entity"]));
        if (entity is null || source!["map"] is not JsonObject map) return null;
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        var readable = await EntityAccess.ReadableAsync(services, entity, roles, ct);   // SCRUM-1171: a read grant loads only the fields it covers
        if (readable is null || !EntityAccess.Covers(readable, entity, map.Select(m => EntityJson.Str(m.Value) ?? ""))) return null;
        var db = services.GetRequiredService<PEMSDbContext>();
        // SCRUM-1154; SCRUM-1184: the form loads only a row its action may write
        var visible = await EntityRows.VisibleAsync(services, db, entity, roles, userName, ct, catalog: catalog, purpose: EntityJson.Str(source["rows"]));
        if (await EntityRows.FindAsync(db, entity, id, visible, ct) is { } row)
            return map.ToDictionary(m => m.Key, m => (string?)EntityJson.Show(entity.ClrType.GetProperty(EntityJson.Str(m.Value)!)!.GetValue(row)), StringComparer.Ordinal);
        // a settings row that does not exist yet (created on first save) shows the defaults of the definition; SCRUM-1064: a user value is resolved on the write, never shown
        if (source["defaults"] is not JsonObject defaults) return null;
        string? Default(string field) => defaults[field] is { } value && !EntityFilters.IsUserValue(value) ? EntityJson.Show(EntityJson.Convert(typeof(string), value)) : null;
        return map.ToDictionary(m => m.Key, m => Default(m.Key), StringComparer.Ordinal);
    }

    /// <summary>SCRUM-782: the values of the form from a read operation of a service (its first row); the form id is the parameter param:id.</summary>
    private static async Task<IReadOnlyDictionary<string, string?>?> ReadAsync(OperationReader operations, JsonObject operation, string id, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var read = new Dictionary<string, string?>
        {
            ["model"] = EntityJson.Str(operation["model"]),
            ["action"] = EntityJson.Str(operation["action"]),
            ["args"] = (operation["args"] as JsonObject)?.ToJsonString(),
        };
        var rows = await operations.ReadAsync(read, "en", roles, null, ct, new Dictionary<string, string?> { ["id"] = id });
        if (rows is null || rows.Count == 0) return null;
        return rows[0].ToDictionary(kv => kv.Key, kv => kv.Value is bool flag ? (flag ? "true" : "false") : Convert.ToString(kv.Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);
    }
}
