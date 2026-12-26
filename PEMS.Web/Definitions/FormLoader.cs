using System.Globalization;
using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

/// <summary>The current values of one row for an edit form, by form field name: from a read operation of a service (<c>load.operation</c>, SCRUM-782) or a record type (SCRUM-34), named by the form's action.</summary>
public sealed class FormLoader(OperationReader? operations = null, RecordFormLoader? records = null)
{
    /// <summary>Null when the row does not exist or the user may not read it.</summary>
    public async Task<IReadOnlyDictionary<string, string?>?> LoadAsync(JsonObject? actionParameters, string id, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        // an operation-backed action (operation.invoke) names its source in "load" (SCRUM-645); a record action names it at the top
        var source = actionParameters?["load"] as JsonObject ?? actionParameters;
        if (source?["operation"] is JsonObject operation && operations is not null) return await ReadAsync(operations, operation, id, roles, ct);
        return records is null || EntityJson.Str(source?["recordType"]) is null ? null : await records.LoadAsync(source!, id, roles, ct);
    }

    /// <summary>SCRUM-1425: <see cref="RecordFormLoader.OldNamesAsync"/> of the action of a form; none when it saves no record.</summary>
    public async Task<IReadOnlyDictionary<string, string>> OldNamesAsync(JsonObject? actionParameters, CancellationToken ct)
        => records is null ? new Dictionary<string, string>() : await records.OldNamesAsync(actionParameters, ct);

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
