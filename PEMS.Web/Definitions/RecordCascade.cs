using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, batch B; P12): what a record.delete takes with it. Without the inputs a delete works as before (a row another record points to is refused).
//   "cascade": [ { "links": "related" },                             this record's link rows of a link-list field (P4)
//                { "linksTo": "related" },                           the link rows of that field that point AT this record
//                { "children": "HelpArticleTranslation" },           the side rows of a child entity of this record (P3)
//                { "recordType": "help.visual", "parent": "article" } the rows of a child model, each deleted through the record engine with its audit row
//                { "lookup": "article" } ]                            the row a lookup of THIS record points to, deleted after the record itself
//   "missing": "ok"                                                  an id that does not exist answers success (default: the record no longer exists)
// Everything runs in the delete's transaction, in the order of the list, before the row itself (lookup: after it). A failing part rolls everything back.

public static class RecordCascade
{
    public const int MaxParts = 10;
    public const int MaxChildRows = 2000;

    public static JsonArray Of(JsonObject? parameters) => parameters?["cascade"] as JsonArray ?? [];

    public static bool MissingOk(JsonObject? parameters) => EntityJson.Str(parameters?["missing"]) == "ok";

    /// <summary>The definition check of <c>cascade</c> and <c>missing</c>.</summary>
    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["missing"] is { } missing && EntityJson.Str(missing) != "ok") errors.Add(new("/missing", "wrong-type", "Def_Err_Type", "missing is \"ok\": an id that does not exist answers success."));
        if (parameters?["cascade"] is not { } node) return;
        if (node is not JsonArray list || list.Count is 0 or > MaxParts) { errors.Add(new("/cascade", "wrong-type", "Def_Err_Type", $"cascade is a list of 1 to {MaxParts} parts.")); return; }
        if (parameters["deactivate"] is JsonValue d && d.TryGetValue<bool>(out var deactivate) && deactivate) errors.Add(new("/cascade", "overlap", "Def_Err_Type", "A delete that deactivates removes no row, so it has no cascade."));
        for (var i = 0; i < list.Count; i++)
        {
            var at = $"/cascade/{i}";
            var ok = list[i] is JsonObject { Count: > 0 } part && (part.Count, part.First().Key) switch
            {
                (1, "links" or "linksTo" or "lookup") => RecordSql.IsName(EntityJson.Str(part.First().Value)),
                (1, "children") => EntityJson.Str(part["children"]) is { Length: > 0 and <= 80 } entity && char.IsAsciiLetter(entity[0]) && entity.All(char.IsAsciiLetterOrDigit),
                (2, _) => RecordSql.IsTypeKey(EntityJson.Str(part["recordType"])) && RecordSql.IsName(EntityJson.Str(part["parent"])),
                _ => false,
            };
            if (!ok) errors.Add(new(at, "wrong-type", "Def_Err_Type", "A part is { links: field }, { linksTo: field }, { children: entity }, { recordType, parent } or { lookup: field }."));
        }
    }

    /// <summary>
    /// The statements of the link and side-row parts for the record <paramref name="id"/> (@p0), in the order of the list; null when a part names a field or an entity the model
    /// does not store that way (the action is not set up). The other parts (a child model, a lookup) are deleted through the record engine.
    /// </summary>
    public static IReadOnlyList<string>? Statements(AdoptedTable? table, JsonArray cascade)
    {
        var statements = new List<string>();
        foreach (var part in cascade.OfType<JsonObject>())
        {
            if (EntityJson.Str(part["links"]) is { } own)
            {
                if (table?.Links.GetValueOrDefault(own) is not { } links) return null;
                statements.Add($"DELETE FROM {links.Links} WHERE {links.Key} = @p0;");
            }
            else if (EntityJson.Str(part["linksTo"]) is { } incoming)
            {
                if (table?.Links.GetValueOrDefault(incoming) is not { } links) return null;
                statements.Add($"DELETE FROM {links.Links} WHERE {links.Value} = @p0;");
            }
            else if (EntityJson.Str(part["children"]) is { } entity)
            {
                var rows = (table?.Children.Values ?? []).Where(c => string.Equals(c.Entity, entity, StringComparison.Ordinal)).Select(c => (c.Child, c.Key)).Distinct().ToList();
                if (rows.Count == 0) return null;
                statements.AddRange(rows.Select(r => $"DELETE FROM {r.Child} WHERE {r.Key} = @p0;"));
            }
        }
        return statements;
    }

    /// <summary>The lookups of other types that the cascade itself empties (<c>{ recordType, parent }</c>): the "in use" check leaves them out.</summary>
    public static IReadOnlySet<(string Type, string Field)> Covered(JsonArray cascade)
        => cascade.OfType<JsonObject>().Where(p => p["recordType"] is not null).Select(p => (EntityJson.Str(p["recordType"]) ?? "", EntityJson.Str(p["parent"]) ?? "")).ToHashSet();

    /// <summary>Whether a row of another record type or model points to the row <paramref name="id"/> through a lookup that is not in <paramref name="except"/>.</summary>
    internal static async Task<bool> InUseAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, IReadOnlySet<(string Type, string Field)> except, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var pointing = (await registry.AllAsync(ct)).Concat(await registry.ModelsAsync(ct));   // SCRUM-1302 (G-LK): a record type may point to a model, and a model to a record type
        foreach (var other in pointing)
            foreach (var f in other.Fields.Where(f => f.Type == "lookup" && f.Target == type.Key && !except.Contains((other.Key, f.Name))))
                if (Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {RecordSql.Quoted(other.Key)} WHERE {RecordSql.Column(other, f.Name)} = @p0) THEN 1 ELSE 0 END;", [id], ct), CultureInfo.InvariantCulture) == 1)
                    return true;
        return false;
    }

    /// <summary>
    /// Runs the parts that come before the record's own row: the link and side-row statements, and the rows of the child models (each with its audit row and rollups).
    /// False when a part is not set up or a child row is in use (the caller rolls back).
    /// </summary>
    internal static async Task<bool> BeforeAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, JsonArray cascade, string? userName, CancellationToken ct)
    {
        if (Statements(type.Adopt is null ? null : ModelAdoptions.TableOf(type.Key), cascade) is not { } statements) return false;
        foreach (var sql in statements) await RecordDb.ExecuteAsync(db, sql, [id], ct);
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        foreach (var part in cascade.OfType<JsonObject>().Where(p => p["recordType"] is not null))
        {
            if (await registry.GetAsync(EntityJson.Str(part["recordType"]), ct) is not { } child || child.Field(EntityJson.Str(part["parent"])) is not { Type: "lookup" } parent || parent.Target != type.Key) return false;
            var rows = await RecordDb.RowsAsync(db, $"SELECT TOP ({(MaxChildRows + 1).ToString(CultureInfo.InvariantCulture)}) {RecordSql.Sys(child, "id")} FROM {RecordSql.Quoted(child.Key)} WHERE {RecordSql.Column(child, parent.Name)} = @p0;", [id], ["id"], ct);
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

    /// <summary>Runs the parts that come after the record's own row: the row each named lookup of the deleted record pointed to. False when such a row is still in use.</summary>
    internal static async Task<bool> AfterAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyDictionary<string, object?> deleted, JsonArray cascade, string? userName, CancellationToken ct)
    {
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        foreach (var name in cascade.OfType<JsonObject>().Select(p => EntityJson.Str(p["lookup"])).OfType<string>())
        {
            if (type.Field(name) is not { Type: "lookup", Target: { } targetKey } || await registry.GetAsync(targetKey, ct) is not { } target || RecordWrites.ReadOnly(target) is not null) return false;
            if (RecordLookups.Id(deleted.GetValueOrDefault(name)) is not { } targetId) continue;
            if (await InUseAsync(services, db, target, targetId, new HashSet<(string, string)>(), ct)) return false;
            await RecordAudit.DeleteAsync(db, target, targetId, userName, ct);
        }
        return true;
    }
}
