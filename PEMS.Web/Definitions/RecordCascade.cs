using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

public static class RecordCascade
{
    public const int MaxParts = 10;
    public const int MaxChildRows = 2000;

    public static JsonArray Of(JsonObject? parameters) => parameters?["cascade"] as JsonArray ?? [];

    public static bool MissingOk(JsonObject? parameters) => Str(parameters?["missing"]) == "ok";

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["missing"] is { } missing && Str(missing) != "ok")
            errors.WrongType("/missing", "missing is \"ok\": an id that does not exist answers success.");
        if (parameters?["cascade"] is not { } node) return;
        if (node is not JsonArray list || list.Count is 0 or > MaxParts)
            { errors.WrongType("/cascade", $"cascade is a list of 1 to {MaxParts} parts."); return; }
        if (On(parameters["deactivate"]))
            errors.Add(new("/cascade", "overlap", "Def_Err_Type", "A delete that deactivates removes no row, so it has no cascade."));
        for (var i = 0; i < list.Count; i++)
        {
            var at = $"/cascade/{i}";
            var ok = list[i] is JsonObject { Count: > 0 } part && (part.Count, part.First().Key) switch
            {
                (1, "links" or "linksTo" or "lookup") => RecordSql.IsName(Str(part.First().Value)),
                (1, "children") => Str(part["children"]) is { Length: > 0 and <= 80 } entity && char.IsAsciiLetter(entity[0])
                    && entity.All(char.IsAsciiLetterOrDigit),
                (2, _) => RecordSql.IsTypeKey(Str(part["model"])) && RecordSql.IsName(Str(part["parent"])),
                _ => false,
            };
            if (!ok) errors.WrongType(at, "A part is { links: field }, { linksTo: field }, { children: entity }, { model, parent } or { lookup: field }.");
        }
    }

    /// <summary>The statements of the link and side-row parts for the record <paramref name="id"/> (@p0), in the order of the list; null when a part names a
    /// field or an entity the model does not store that way (the action is not set up).</summary>
    public static IReadOnlyList<string>? Statements(AdoptedTable? table, JsonArray cascade)
    {
        var statements = new List<string>();
        foreach (var part in cascade.OfType<JsonObject>())
        {
            if (Str(part["links"]) is { } own)
            {
                if (table?.Links.GetValueOrDefault(own) is not { } links) return null;
                statements.Add($"DELETE FROM {links.Links} WHERE {links.Key} = @p0;");
            }
            else if (Str(part["linksTo"]) is { } incoming)
            {
                if (table?.Links.GetValueOrDefault(incoming) is not { } links) return null;
                statements.Add($"DELETE FROM {links.Links} WHERE {links.Value} = @p0;");
            }
            else if (Str(part["children"]) is { } entity)
            {
                var rows = (table?.Children.Values ?? []).Where(c => string.Equals(c.Entity, entity, StringComparison.Ordinal)).Select(c => (c.Child, c.Key))
                    .Distinct().ToList();
                if (rows.Count == 0) return null;
                statements.AddRange(rows.Select(r => $"DELETE FROM {r.Child} WHERE {r.Key} = @p0;"));
            }
        }
        return statements;
    }

    /// <summary>The lookups of other types that the cascade itself empties (<c>{ model, parent }</c>): the "in use" check leaves them out.</summary>
    public static IReadOnlySet<(string Type, string Field)> Covered(JsonArray cascade)
        => cascade.OfType<JsonObject>().Where(p => p["model"] is not null).Select(p => (Str(p["model"]) ?? "", Str(p["parent"]) ?? "")).ToHashSet();

    /// <summary>Whether a row of another model points to the row <paramref name="id"/> through a lookup that is not in <paramref name="except"/>, or keeps its
    /// value as a choice.</summary>
    internal static async Task<bool> InUseAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id,
        IReadOnlySet<(string Type, string Field)> except, CancellationToken ct)
    {
        var models = await services.GetRequiredService<RecordModelRegistry>().ModelsAsync(ct);
        return await AnyAsync(db, models.SelectMany(other => other.Fields
            .Where(f => f.Type == "lookup" && f.Target == type.Key && !except.Contains((other.Key, f.Name)))
            .Select(f => $"SELECT 1 FROM {RecordSql.Quoted(other.Key)} WHERE {RecordSql.Column(other, f.Name)} = @p0")).Concat(Keeping(models, type)), id, ct);
    }

    /// <summary>Whether a row of another model keeps the value of this row of a value list: a choice field whose list is the model.</summary>
    internal static async Task<bool> ValueKeptAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id, CancellationToken ct)
    {
        return await AnyAsync(db, Keeping(await services.GetRequiredService<RecordModelRegistry>().ModelsAsync(ct), type), id, ct);
    }

    private static IEnumerable<string> Keeping(IEnumerable<RecordModel> models, RecordModel type)
        => type.OptionValue is not { } value || type.Field(value) is null ? [] : models.SelectMany(other => other.Fields.Where(f => f.List == type.Key)
            .Select(f => $"SELECT 1 FROM {RecordSql.Quoted(other.Key)} o JOIN {RecordSql.Quoted(type.Key)} l "
                + $"ON l.{RecordSql.Column(type, value)} = o.{RecordSql.Column(other, f.Name)} WHERE l.{RecordSql.Column(type, "id")} = @p0"));

    // one question to the database for all the places
    private static async Task<bool> AnyAsync(PEMSDbContext db, IEnumerable<string> rows, int id, CancellationToken ct)
        => string.Join(" OR ", rows.Select(r => $"EXISTS ({r})")) is { Length: > 0 } any
            && await RecordDb.CountAsync(db, $"SELECT CASE WHEN {any} THEN 1 ELSE 0 END;", [id], ct) == 1;

    /// <summary>Runs the parts that come before the record's own row: the link and side-row statements, and the rows of the child models (each with its audit
    /// row and rollups). False when a part is not set up or a child row is in use (the caller rolls back).</summary>
    internal static async Task<bool> BeforeAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, int id, JsonArray cascade, string? userName,
        CancellationToken ct)
    {
        if (Statements(type.Adopt is null ? null : ModelAdoptions.TableOf(type.Key), cascade) is not { } statements) return false;
        foreach (var sql in statements) await RecordDb.ExecuteAsync(db, sql, [id], ct);
        var registry = services.GetRequiredService<RecordModelRegistry>();
        foreach (var part in cascade.OfType<JsonObject>().Where(p => p["model"] is not null))
        {
            if (await registry.GetAsync(Str(part["model"]), ct) is not { } child || child.Field(Str(part["parent"])) is not { Type: "lookup" } parent
                || parent.Target != type.Key)
                return false;
            var rows = await RecordDb.RowsAsync(db,
                $"SELECT TOP ({(MaxChildRows + 1).ToString(CultureInfo.InvariantCulture)}) {RecordSql.Column(child, "id")} FROM {RecordSql.Quoted(child.Key)} "
                + $"WHERE {RecordSql.Column(child, parent.Name)} = @p0;", [id], ["id"], ct);
            if (rows.Count > MaxChildRows) return false;
            foreach (var row in rows)
            {
                if (RecordLookups.Id(row["id"]) is not { } childId) continue;
                if (await InUseAsync(services, db, child, childId, new HashSet<(string, string)>(), ct)) return false;
                await RecordAudit.DeleteAsync(db, child, childId, userName, ct);
            }
        }
        return true;
    }

    /// <summary>Runs the parts that come after the record's own row: the row each named lookup of the deleted record pointed to. False when such a row is still
    /// in use.</summary>
    internal static async Task<bool> AfterAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, IReadOnlyDictionary<string, object?> deleted,
        JsonArray cascade, string? userName, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordModelRegistry>();
        foreach (var name in cascade.OfType<JsonObject>().Select(p => Str(p["lookup"])).OfType<string>())
        {
            if (type.Field(name) is not { Type: "lookup", Target: { } targetKey } || await registry.GetAsync(targetKey, ct) is not { } target
                || RecordWrites.ReadOnly(target) is not null)
                return false;
            if (RecordLookups.Id(deleted.GetValueOrDefault(name)) is not { } targetId) continue;
            if (await InUseAsync(services, db, target, targetId, new HashSet<(string, string)>(), ct)) return false;
            await RecordAudit.DeleteAsync(db, target, targetId, userName, ct);
        }
        return true;
    }
}
