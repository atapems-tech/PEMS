using System.Data.Common;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// a model whose rows follow the rows of another one: every active row of it that no row of the model points to yet gets one at the start of the application.
//   "follows": { "field": "supplier", "values": { "name": "{name}", "code": "{supplier-code}", "kind": "Supplier" } }
// (sectioned: storage.follows). field is the lookup of the model to the followed one; values are the other fields of the new row: a text with {field} parts of
// the followed row, or a plain value. It only adds: a row of the model that exists is never changed, and one that was switched off is not made again. The write
// is the model's own create (its rules, numbering and audit).

/// <summary>The follows input of a model: the lookup field that names the followed row, and the values of a new row.</summary>
public sealed record RecordFollow(string Field, IReadOnlyDictionary<string, JsonNode?> Values);

public static class RecordFollows
{
    /// <summary>The most rows one start adds for a model; the rest follow at the next start.</summary>
    public const int MaxRows = 5000;

    public static RecordFollow? Parse(JsonNode? node)
        => node is JsonObject o && Str(o["field"]) is { } field
            ? new(field, (o["values"] as JsonObject ?? []).ToDictionary(v => v.Key, v => v.Value?.DeepClone(), StringComparer.Ordinal)) : null;

    public static void Validate(JsonNode? node, RecordType? type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.WrongType("/follows", "follows is { field, values }."); return; }
        errors.ExpectOnly(o, CatalogInputs.Of("model.follows"), "/follows", "an input of follows");
        if (o["values"] is not JsonObject { Count: > 0 } values) { errors.Required("/follows/values", "values gives the other fields of a new row."); return; }
        if (type is null) return;
        if (type.Field(Str(o["field"])) is not { Type: "lookup" }) errors.UnknownField("/follows/field", "field is a lookup of the model to the followed one.");
        foreach (var (name, value) in values)
        {
            if (type.Fields.All(f => f.Name != name)) errors.UnknownField("/follows/values/" + name, $"'{name}' is not a field of the model.");
            if (Str(value) is { } text && EntityLabel.IsTemplate(text) && !RecordLookups.IsLabel(text))
                errors.UnknownField("/follows/values/" + name, "A value names fields of the followed model.");
        }
    }

    /// <summary>The values of the new row for one row of the table (its key under <c>id</c>). Pure.</summary>
    public static Dictionary<string, object?> RowOf(RecordFollow follow, IReadOnlyDictionary<string, object?> source)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { [follow.Field] = source.GetValueOrDefault("id") };
        foreach (var (name, node) in follow.Values)
            row[name] = node is not JsonValue value ? null
                : value.TryGetValue<string>(out var text)
                    ? (EntityLabel.IsTemplate(text) ? RecordLookups.Compose(text, n => source.GetValueOrDefault(n)) is { } made && made.Trim().Length > 0
                    ? made.Trim() : null : text)
                : value.TryGetValue<bool>(out var flag) ? flag : value.TryGetValue<decimal>(out var number) ? number : null;
        return row;
    }

    /// <summary>The active rows of <paramref name="source"/> that no row of the model follows yet.</summary>
    internal static string MissingSql(RecordType type, RecordFollow follow, RecordType source, IReadOnlyList<string> fields)
    {
        var id = RecordSql.Column(source, "id");
        var active = RecordFields.Of(source, "is-active") is null ? "1 = 1" : RecordSql.Column(source, "is-active") + " = 1";
        var rows = $"SELECT {id} AS [id]{string.Concat(fields.Select((f, i) => $", {RecordSql.Column(source, f)} AS [v{i}]"))} FROM "
            + $"{RecordSql.Quoted(source.Key)} WHERE {active}";
        return $"SELECT TOP ({MaxRows}) s.* FROM ({rows}) s WHERE NOT EXISTS (SELECT 1 FROM {RecordSql.Quoted(type.Key)} m WHERE "
            + $"m.{RecordSql.Column(type, follow.Field)} = s.[id]) ORDER BY s.[id];";
    }

    /// <summary>The start of the application: every model with follows gets its missing rows. Returns the problems, one per model.</summary>
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) return problems;
        var records = services.GetRequiredService<IRecordCreator>();
        var registry = new RecordTypeRegistry(services.GetRequiredService<IDefinitionStore>());
        foreach (var type in await registry.ModelsAsync(ct))
        {
            if (type.Follows is not { } follow) continue;
            try
            {
                if (await registry.GetAsync(type.Field(follow.Field)?.Target, ct) is not { } followed)
                    { problems.Add($"model {type.Key}: the model that '{follow.Field}' follows is not known"); continue; }
                var fields = follow.Values.Values.Select(Str).OfType<string>().Where(EntityLabel.IsTemplate).SelectMany(RecordLookups.Names)
                    .Where(f => RecordFields.Of(followed, f) is not null).Distinct(StringComparer.Ordinal).ToList();
                var refused = new List<string>();
                foreach (var source in await RecordDb.RowsAsync(db, MissingSql(type, follow, followed, fields), [], ["id", .. fields], ct))
                    if ((await records.CreateAsync(type.Key, RowOf(follow, new Dictionary<string, object?>(source, StringComparer.Ordinal)), "system", ct: ct))
                        .Refusal is { } error) refused.Add($"{source["id"]}: {error}");
                if (refused.Count > 0)
                    problems.Add($"model {type.Key}: {refused.Count} row(s) of {followed.Key} got no row ({string.Join("; ", refused.Take(3))})");
            }
            catch (Exception ex) when (ex is DbException or ArgumentException or InvalidOperationException) { problems.Add($"model {type.Key}: the rows that "
                + $"follow '{follow.Field}' were not made: {ex.Message}"); }
        }
        return problems;
    }
}
