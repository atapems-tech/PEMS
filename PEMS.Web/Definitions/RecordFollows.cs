using System.Data.Common;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1130: a model whose rows follow the rows of a platform table: every active row of the table that no row of the model points to yet gets one at the start of the application.
//   "follows": { "entity": "Vendor", "field": "vendor", "values": { "name": "{Name}", "code": "{VendorCode}", "party-type": "Vendor" } }
// (sectioned: storage.follows). field is the lookup of the model to that table; values are the other fields of the new row: a text with {Property} parts of the row, or a plain value.
// It only adds: a row of the model that exists is never changed, and one that was switched off is not made again. The write is the model's own create (its rules, numbering and audit).

/// <summary>The follows input of a model: the platform table, the lookup field that names its row, and the values of a new row.</summary>
public sealed record RecordFollow(string Entity, string Field, IReadOnlyDictionary<string, JsonNode?> Values);

public static class RecordFollows
{
    /// <summary>The most rows one start adds for a model; the rest follow at the next start.</summary>
    public const int MaxRows = 5000;

    public static RecordFollow? Parse(JsonNode? node)
        => node is JsonObject o && EntityJson.Str(o["entity"]) is { } entity && EntityJson.Str(o["field"]) is { } field
            ? new(entity, field, (o["values"] as JsonObject ?? []).ToDictionary(v => v.Key, v => v.Value?.DeepClone(), StringComparer.Ordinal)) : null;

    public static void Validate(JsonNode? node, RecordType? type, EntityCatalog catalog, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new("/follows", "wrong-type", "Def_Err_Type", "follows is { entity, field, values }.")); return; }
        foreach (var p in o) if (p.Key is not ("entity" or "field" or "values")) errors.Add(new("/follows/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not an input of follows."));
        var entity = EntityJson.Str(o["entity"]);
        if (entity is null || catalog.Get(entity) is null) errors.Add(new("/follows/entity", "unknown-field", "Def_Err_UnknownField", "entity is a platform table of the catalog."));
        if (type is null) return;
        if (EntityJson.Str(o["field"]) is not { } field || type.Fields.FirstOrDefault(f => f.Name == field) is not { } lookup || RecordEntityLookups.EntityName(lookup.Target) != entity)
            errors.Add(new("/follows/field", "unknown-field", "Def_Err_UnknownField", "field is a lookup of the model to that table (entity:Name)."));
        if (o["values"] is not JsonObject { Count: > 0 } values) { errors.Add(new("/follows/values", "required", "Def_Err_Required", "values gives the other fields of a new row.")); return; }
        foreach (var (name, value) in values)
        {
            if (type.Fields.All(f => f.Name != name)) errors.Add(new("/follows/values/" + name, "unknown-field", "Def_Err_UnknownField", $"'{name}' is not a field of the model."));
            if (EntityJson.Str(value) is { } text && EntityLabel.IsTemplate(text) && (entity is null || RecordEntityLookups.Problem(catalog, entity, text) is not null))
                errors.Add(new("/follows/values/" + name, "unknown-field", "Def_Err_UnknownField", "A value names readable properties of the table."));
        }
    }

    /// <summary>The values of the new row for one row of the table (its key under <c>id</c>). Pure.</summary>
    public static Dictionary<string, object?> RowOf(RecordFollow follow, IReadOnlyDictionary<string, object?> source)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [follow.Field] = source.GetValueOrDefault("id") };
        foreach (var (name, node) in follow.Values)
            row[name] = node is not JsonValue value ? null
                : value.TryGetValue<string>(out var text) ? (EntityLabel.IsTemplate(text) ? RecordLookups.Compose(text, n => source.GetValueOrDefault(n)) is { } made && made.Trim().Length > 0 ? made.Trim() : null : text)
                : value.TryGetValue<bool>(out var flag) ? flag : value.TryGetValue<decimal>(out var number) ? number : null;
        return row;
    }

    /// <summary>The rows of the table that no row of the model follows yet.</summary>
    internal static string MissingSql(RecordType type, RecordFollow follow, AdoptedTable table, string key, IReadOnlyList<string> properties)
        => $"SELECT TOP ({MaxRows}) s.{key}{string.Concat(properties.Select(p => ", s." + table.Columns[p]))} FROM {table.Table} s WHERE {(table.Columns.GetValueOrDefault("IsActive") is { } active ? $"s.{active} = 1" : "1 = 1")}"
            + $" AND NOT EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)} m WHERE m.{RecordSql.Column(type, follow.Field)} = s.{key}) ORDER BY s.{key};";

    /// <summary>The start of the application: every model with follows gets its missing rows. Returns the problems, one per model.</summary>
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) return problems;
        var catalog = services.GetRequiredService<EntityCatalog>();
        var records = services.GetRequiredService<IRecordCreator>();
        foreach (var type in await new RecordTypeRegistry(services.GetRequiredService<IDefinitionStore>()).ModelsAsync(ct))
        {
            if (type.Follows is not { } follow) continue;
            try
            {
                if (catalog.Get(follow.Entity) is not { } entity || RecordRowAccess.EntityTable(db.Model, follow.Entity) is not { } table || table.Columns.GetValueOrDefault(entity.KeyProperty) is not { } key)
                { problems.Add($"model {type.Key}: the table '{follow.Entity}' it follows is not known"); continue; }
                var properties = follow.Values.Values.Select(EntityJson.Str).OfType<string>().Where(EntityLabel.IsTemplate).SelectMany(RecordLookups.Names).Where(table.Columns.ContainsKey).Distinct(StringComparer.Ordinal).ToList();
                var refused = new List<string>();
                foreach (var source in await RecordDb.RowsAsync(db, MissingSql(type, follow, table, key, properties), [], ["id", .. properties], ct))
                    if ((await records.CreateAsync(type.Key, RowOf(follow, new Dictionary<string, object?>(source, StringComparer.Ordinal)), "system", ct: ct)).Refusal is { } error) refused.Add($"{source["id"]}: {error}");
                if (refused.Count > 0) problems.Add($"model {type.Key}: {refused.Count} row(s) of {follow.Entity} got no row ({string.Join("; ", refused.Take(3))})");
            }
            catch (Exception ex) when (ex is DbException or ArgumentException or InvalidOperationException) { problems.Add($"model {type.Key}: the rows that follow {follow.Entity} were not made: {ex.Message}"); }
        }
        return problems;
    }
}
