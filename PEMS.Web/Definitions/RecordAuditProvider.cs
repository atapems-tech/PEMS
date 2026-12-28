using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// the audit history of one record as a grid source:
/// <c>{ "kind": "grid", "provider": "record-audit", "parameters": { "recordType": "help.article", "also": ["HelpArticleTranslation"], "limit": 100, "roles":
/// ["SystemAdmin"] } }</c>, asked as <c>/d/{key}?f.id={id}</c>. The rows of the audit log whose entity is the record type's
/// (<see cref="RecordAudit.EntityOf"/>) or one of <c>also</c> and whose key is the id, newest first (then the highest log id): <c>timestamp</c>,
/// <c>entityName</c>, <c>action</c>, <c>changes</c> (the summary as it was written: a masked value stays <c>[changed]</c>), <c>userName</c>, <c>id</c>.
/// <c>limit</c> is 1 to 500 (100 when left out). The reader needs the read right of the record type, the record must exist and pass row access (a record the
/// reader may not see has no history), and <c>roles</c>, when given, names who may read the history. Read only: the log feeds no decision.
/// </summary>
public sealed class RecordAuditProvider(IServiceScopeFactory scopes) : DefinitionHandler("record-audit"), IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const int DefaultLimit = 100, MaxLimit = 500, MaxAlso = 5;

    private static readonly System.Text.RegularExpressions.Regex EntityName = new("^[A-Za-z][A-Za-z0-9.-]{0,127}$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        if (parameters?["also"] is { } also
            && (also is not JsonArray names || names.Count is 0 or > MaxAlso || names.Any(n => !EntityName.IsMatch(Str(n) ?? ""))))
            errors.WrongType("/also", $"also is a list of 1 to {MaxAlso} entity names whose audit rows carry the same key (for example the rows of a side "
                + "table).");
        if (parameters?["limit"] is { } limit && !(limit is JsonValue lv && lv.TryGetValue<int>(out var cap) && cap is >= 1 and <= MaxLimit))
            errors.WrongType("/limit", $"limit is a whole number from 1 to {MaxLimit} ({DefaultLimit} when left out).");
        // "fields": only the changes of these columns (a row without one of them is left out); "gate": a named row gate of the model the reader must pass, else
        // there is no history
        if (parameters?["fields"] is { } only
            && (only is not JsonArray onlyNames || onlyNames.Count is 0 or > 20 || onlyNames.Any(n => !EntityName.IsMatch(Str(n) ?? ""))))
            errors.WrongType("/fields", "fields is a list of 1 to 20 column names as the audit log writes them.");
        if (parameters?["gate"] is { } gate && Str(gate) is not { Length: > 0 })
            errors.WrongType("/gate", "gate is the name of a row gate of the model.");
        if (parameters?["roles"] is { } roles && (roles is not JsonArray list || list.Count == 0 || list.Any(r => string.IsNullOrWhiteSpace(Str(r)))))
            errors.WrongType("/roles", "roles is a list of role names: who may read the history beside the read right of the record.");
    }

    /// <summary>The roles the definition names (null: none named) hold one of the reader's.</summary>
    public static bool RoleAllows(string? rolesJson, IReadOnlyCollection<string> roles)
    {
        if (rolesJson is null) return true;
        JsonNode? node;
        try { node = JsonNode.Parse(rolesJson); }
        catch (System.Text.Json.JsonException) { return false; }
        return node is JsonArray named && named.Select(Str).OfType<string>().Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The entity names the history reads: the record type's own, then <c>also</c>.</summary>
    public static IReadOnlyList<string> Entities(RecordType type, string? alsoJson)
    {
        JsonNode? node;
        try { node = alsoJson is null ? null : JsonNode.Parse(alsoJson); }
        catch (System.Text.Json.JsonException) { node = null; }
        return (node as JsonArray ?? []).Select(Str).OfType<string>().Where(n => EntityName.IsMatch(n)).Take(MaxAlso).Prepend(RecordAudit.EntityOf(type))
            .Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The parts of a change summary ("Name: old -> new | ...") that are of <paramref name="fields"/>; null when it has none. Pure.</summary>
    public static string? Only(string? summary, IReadOnlyCollection<string> fields)
    {
        var parts = (summary ?? "").Split(" | ").Where(p => fields.Any(f => p.StartsWith(f + ": ", StringComparison.OrdinalIgnoreCase))).ToList();
        return parts.Count == 0 ? null : string.Join(" | ", parts);
    }

    /// <summary>The cap of a source (<c>limit</c>, else <see cref="DefaultLimit"/>).</summary>
    public static int Limit(string? limit) => RecordLookups.Id(limit) is { } cap && cap is >= 1 and <= MaxLimit ? cap : DefaultLimit;

    /// <summary>The read of the history of the record <paramref name="id"/>; the values go into <paramref name="parameters"/>.</summary>
    public static string Sql(IReadOnlyList<string> entities, int id, int limit, List<object?> parameters)
    {
        string Param(object? value) => RecordDb.Param(parameters, value);
        var top = Param(limit);
        var names = string.Join(", ", entities.Select(e => Param(e)));
        return $"SELECT TOP ({top}) [Timestamp], [EntityName], [Action], [ChangedFieldsSummary], [UserName] FROM [dbo].[AuditLogs] WHERE [EntityName] IN "
            + $"({names}) AND [EntityKeyValue] = {Param(id.ToString(CultureInfo.InvariantCulture))} ORDER BY [Timestamp] DESC, [AuditLogId] DESC;";
    }

    /// <summary>The read of the record type and the named roles, as the run asks them first.</summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
        => await RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct)
            && RoleAllows(request.Parameters.GetValueOrDefault("roles"), request.Roles);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var asked = request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, "id", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        if (RecordLookups.Id(asked) is not { } id || id <= 0) return ([], 0);
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        // the gate, in order: the read right of the record type, the record (it exists and the reader may see it), then the named roles
        var type = (await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct)).Readable();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is null || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct))
            return ([], 0);
        if (!RoleAllows(request.Parameters.GetValueOrDefault("roles"), request.Roles)) throw new UnauthorizedAccessException();
        if (request.Parameters.GetValueOrDefault("gate") is { Length: > 0 } gateName
            && !(await RecordGates.AllowedAsync(services, db, type, gateName, [id], request.Roles, request.UserName, ct)).Contains(id))
            return ([], 0);
        var parameters = new List<object?>();
        var sql = Sql(Entities(type, request.Parameters.GetValueOrDefault("also")), id, Limit(request.Parameters.GetValueOrDefault("limit")), parameters);
        var rows = await RecordDb.RowsAsync(db, sql, parameters, ["timestamp", "entityName", "action", "changes", "userName"], ct);
        if (request.Parameters.GetValueOrDefault("fields") is { } onlyJson)
        {
            var only = EntityJson.Names(JsonNode.Parse(onlyJson)).ToList();
            foreach (var row in rows) row["changes"] = Only(row["changes"] as string, only);
            rows = rows.Where(r => r["changes"] is not null).ToList();
        }
        foreach (var row in rows)
        {
            foreach (var k in row.Keys.ToList()) row[k] = RecordValues.Shown(row[k]);
            row["id"] = id;
        }
        return (rows.Cast<object>().ToList(), rows.Count);
    }
}
