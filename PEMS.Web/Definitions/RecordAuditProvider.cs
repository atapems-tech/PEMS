using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The audit history of one record as a grid source: <c>{ "kind": "grid", "provider": "record-audit", "parameters": { "model": "help.article",
/// "also": ["HelpArticleTranslation"], "roles": ["SystemAdmin"] } }</c>, asked as <c>/d/{key}?f.id={id}</c>.</summary>
public sealed class RecordAuditProvider(IServiceScopeFactory scopes) : DefinitionHandler("record-audit"), IGridDataProvider, IAccessGate<GridDataRequest>
{
    public const int MaxLimit = 500, MaxAlso = 5;

    private static readonly System.Text.RegularExpressions.Regex EntityName = new("^[A-Za-z][A-Za-z0-9.-]{0,127}$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    protected override void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        if (parameters?["also"] is { } also
            && (also is not JsonArray names || names.Count is 0 or > MaxAlso || names.Any(n => !EntityName.IsMatch(Str(n) ?? ""))))
            errors.WrongType("/also", $"also is a list of 1 to {MaxAlso} entity names whose audit rows carry the same key (for example the rows of a side "
                + "table).");
        errors.Expect(parameters?["limit"], n => WholeNumber(n) is >= 1 and <= MaxLimit, "/limit",
            $"limit is a whole number from 1 to {MaxLimit} (every row when left out).");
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

    /// <summary>The entity names the history reads: the model's own, then <c>also</c>.</summary>
    public static IReadOnlyList<string> Entities(RecordModel type, string? alsoJson)
    {
        JsonNode? node;
        try { node = alsoJson is null ? null : JsonNode.Parse(alsoJson); }
        catch (System.Text.Json.JsonException) { node = null; }
        return (node as JsonArray ?? []).Select(Str).OfType<string>().Where(n => EntityName.IsMatch(n)).Take(MaxAlso).Prepend(RecordAudit.EntityOf(type))
            .Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>The parts of a change summary ("Name: old -> new |...") that are of <paramref name="fields"/>; null when it has none. Pure.</summary>
    public static string? Only(string? summary, IReadOnlyCollection<string> fields)
    {
        var parts = (summary ?? "").Split(" | ").Where(p => fields.Any(f => p.StartsWith(f + ": ", StringComparison.OrdinalIgnoreCase))).ToList();
        return parts.Count == 0 ? null : string.Join(" | ", parts);
    }

    /// <summary>The most rows the source gives on all its pages (<c>limit</c>), for a pipeline that reads them together; else every row.</summary>
    public static int Limit(string? limit) => RecordLookups.Id(limit) is { } cap && cap is >= 1 and <= MaxLimit ? cap : int.MaxValue;

    /// <summary>The audit rows of the record <paramref name="id"/>, of <paramref name="fields"/> only those that changed one of them; the values go into
    /// <paramref name="parameters"/>.</summary>
    public static string From(IReadOnlyList<string> entities, int id, IReadOnlyCollection<string> fields, List<object?> parameters)
    {
        string Param(object? value) => RecordDb.Param(parameters, value);
        var names = string.Join(", ", entities.Select(e => Param(e)));
        var key = Param(id.ToString(CultureInfo.InvariantCulture));
        var changed = fields.SelectMany(f => new[] { $"{f}: %", $"% | {f}: %" }).Select(like => $"[ChangedFieldsSummary] LIKE {Param(like)}").ToList();
        return $" FROM [dbo].[AuditLogs] WHERE [EntityName] IN ({names}) AND [EntityKeyValue] = {key}"
            + (changed.Count == 0 ? "" : $" AND ({string.Join(" OR ", changed)})");
    }

    /// <summary>One page of the rows, newest first, of the first <paramref name="total"/>; null: the page is behind them.</summary>
    public static string? Page(string from, GridRequest grid, int total, List<object?> parameters)
    {
        var skip = (Math.Max(grid.Page, 1) - 1L) * grid.PageSize;
        return skip >= total ? null
            : $"SELECT [Timestamp], [EntityName], [Action], [ChangedFieldsSummary], [UserName]{from} ORDER BY [Timestamp] DESC, [AuditLogId] DESC "
                + $"OFFSET {RecordDb.Param(parameters, skip)} ROWS FETCH NEXT {RecordDb.Param(parameters, Math.Min(grid.PageSize, total - skip))} ROWS ONLY;";
    }

    /// <summary>The read of the model and the named roles, as the run asks them first.</summary>
    public async Task<bool> MayAsync(GridDataRequest request, CancellationToken ct)
        => await RecordAccess.MayReadAsync(scopes, request.Parameters, request.Roles, ct)
            && RoleAllows(request.Parameters.GetValueOrDefault("roles"), request.Roles);

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var asked = request.Grid.Filters.FirstOrDefault(f => string.Equals(f.Field, "id", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        if (RecordLookups.Id(asked) is not { } id || id <= 0) return ([], 0);
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        // the gate, in order: the read right of the model, the record (it exists and the reader may see it), then the named roles
        var type = (await RecordAccess.ReadGateAsync(services, request.Parameters, request.Roles, ct)).Readable();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (await RecordFields.RowAsync(db, type, id, ct) is null || !await RecordRowAccess.CanSeeAsync(db, type, id, request.Roles, request.UserName, ct))
            return ([], 0);
        if (!RoleAllows(request.Parameters.GetValueOrDefault("roles"), request.Roles)) throw new UnauthorizedAccessException();
        if (request.Parameters.GetValueOrDefault("gate") is { Length: > 0 } gateName
            && !(await RecordGates.AllowedAsync(services, db, type, gateName, [id], request.Roles, request.UserName, ct)).Contains(id))
            return ([], 0);
        var parameters = new List<object?>();
        var only = EntityJson.Names(request.Parameters.Json("fields")).ToList();
        var from = From(Entities(type, request.Parameters.GetValueOrDefault("also")), id, only, parameters);
        var total = Math.Min(await RecordDb.CountAsync(db, $"SELECT COUNT(*){from};", parameters, ct), Limit(request.Parameters.GetValueOrDefault("limit")));
        if (Page(from, request.Grid, total, parameters) is not { } sql) return ([], total);
        var rows = await RecordDb.RowsAsync(db, sql, parameters, ["timestamp", "entityName", "action", "changes", "userName"], ct);
        foreach (var row in rows)
        {
            if (only.Count > 0) row["changes"] = Only(row["changes"] as string, only);
            foreach (var k in row.Keys.ToList()) row[k] = RecordValues.Shown(row[k]);
            row["id"] = id;
        }
        await RecordChangeTexts.ApplyAsync(services, db, type, rows, "changes", "changesText", request.Roles, request.UserName, request.Culture, ct);
        return (rows.Cast<object>().ToList(), total);
    }
}
