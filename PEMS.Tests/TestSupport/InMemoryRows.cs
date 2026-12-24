using System.Text.Json.Nodes;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1350: the rows of a SHIPPED grid source over the in-memory tables. A rows-pipeline is run by the engine's own stages (<see cref="ShippedRows"/>); a record or an entity source is read here with
/// its fixed where, its lookups, its computed columns and its names. No rights, no paging; the rows come in the order of their ids.
/// </summary>
public sealed partial class InMemoryRecordSteps
{
    public static List<Dictionary<string, object?>> Rows(PEMSDbContext db, string source, IReadOnlyDictionary<string, string?> given,
        Dictionary<string, List<Dictionary<string, object?>>>? byHand = null)   // byHand: the rows of a stored source this stand-in cannot read (link lists)
        => new ShippedRows(DateTime.Now, byHand ?? []) { ReadStored = (key, asked) => Stored(db, key, asked) }.Read(source, given);

    private static List<Dictionary<string, object?>> Stored(PEMSDbContext db, string key, IReadOnlyDictionary<string, string?> given)
    {
        var source = ShippedRows.Source(key);
        var p = (JsonObject)source["parameters"]!;
        return (string?)source["provider"] switch
        {
            "record" => RecordRows(db, p, given),
            "entity" => EntityRowsOf(db, p, given),
            var other => throw new NotSupportedException($"A {other} source has no stand-in."),
        };
    }

    /// <summary>The rows of a record source with its <c>phase</c> columns, which the engine fills for the roles before it works out the computed columns; in the order of its <c>sort</c>.</summary>
    public static async Task<List<Dictionary<string, object?>>> PhasedRowsAsync(IServiceProvider services, PEMSDbContext db, JsonObject p, IReadOnlyDictionary<string, string?> given, IReadOnlyList<string> roles)
    {
        var rows = LabelledRows(db, p, given);
        foreach (var slug in (p["sort"] as JsonArray ?? []).Select(s => (string)s!).Reverse()) rows = rows.OrderBy(r => r.GetValueOrDefault(slug)).ToList();
        await PhaseColumns.FillAsync(services, p[PhaseColumns.Property], (string)p[PhaseColumns.Property]!["record"]!, rows, roles, "en");
        return Named(p, rows);
    }

    private static List<Dictionary<string, object?>> RecordRows(PEMSDbContext db, JsonObject p, IReadOnlyDictionary<string, string?> given) => Named(p, LabelledRows(db, p, given));

    private static List<Dictionary<string, object?>> LabelledRows(PEMSDbContext db, JsonObject p, IReadOnlyDictionary<string, string?> given)
    {
        var model = new Model(db, (string)p["recordType"]!);
        if (RecordWhereLists.Resolve(p["where"] as JsonObject ?? [], given.GetValueOrDefault) is not { } where) return [];
        var rows = model.Rows(db).Select(model.Row).ToList();
        foreach (var path in where.Select(w => w.Key).Where(k => k.Contains('.')))   // a field of the row a lookup points to
        {
            var (from, of) = (path[..path.IndexOf('.')], path[(path.IndexOf('.') + 1)..]);
            var targets = Labelled(db, model.Kind.Field(from)!.Target!);
            foreach (var row in rows) row[path] = Word(row[from]) is { } id ? targets.GetValueOrDefault(id)?.GetValueOrDefault(of) : null;
        }
        rows = rows.Where(r => Fits(db, r, where, name => given.GetValueOrDefault(name))).ToList();
        foreach (var look in (p["lookups"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var from = (string?)look["field"] ?? (string)look["from"]!;
            var labels = Labelled(db, (string?)look["target"] ?? model.Kind.Field(from)!.Target!);
            var columns = (look["columns"] as JsonObject ?? []).Select(c => (Name: c.Key, Of: (string)c.Value!))
                .Append(((string)look["name"]!, look["label"] is JsonObject texts ? ((string)texts["en"]!).Trim('{', '}') : (string)look["label"]!)).ToList();
            foreach (var row in rows)
            {
                var target = Word(row.GetValueOrDefault(from)) is { } id ? labels.GetValueOrDefault(id) : null;
                foreach (var (name, of) in columns) row[name] = target?.GetValueOrDefault(of);
            }
        }
        return rows;
    }

    private static List<Dictionary<string, object?>> Named(JsonObject p, List<Dictionary<string, object?>> rows)
    {
        var computed = (p["computed"] as JsonArray ?? []).Where(c => c!["gate"] is null).Select(c => c!.DeepClone()).ToArray();
        foreach (var row in rows)
        {
            if (computed.Length > 0) RecordReadColumns.FillComputed([row], new JsonArray(computed.Select(c => c.DeepClone()).ToArray()), new Dictionary<string, object?>(), [], DateTime.Now, "en");
            foreach (var (name, slug) in p["as"] as JsonObject ?? []) row[name] = row.GetValueOrDefault((string)slug!);
        }
        return rows;
    }

    /// <summary>The rows a lookup points to, by id: the columns of an entity by their property names, the ones of a model by their slugs.</summary>
    private static Dictionary<string, Dictionary<string, object?>> Labelled(PEMSDbContext db, string target)
    {
        if (target.StartsWith("entity:", StringComparison.Ordinal))
            return Entities(db, target[7..], out var type, out var key).ToDictionary(e => Word(type.GetProperty(key)!.GetValue(e))!,
                e => type.GetProperties().Where(x => x.GetIndexParameters().Length == 0).ToDictionary(x => x.Name, x => x.GetValue(e), StringComparer.Ordinal));
        var other = new Model(db, target);
        return other.Rows(db).Select(other.Row).ToDictionary(r => Word(r["id"])!);
    }

    private static List<Dictionary<string, object?>> EntityRowsOf(PEMSDbContext db, JsonObject p, IReadOnlyDictionary<string, string?> given)
    {
        var rows = Entities(db, (string)p["entity"]!, out var type, out var id);
        return rows.Where(e => (p["where"] as JsonObject ?? []).All(w => Same(type.GetProperty(w.Key)!.GetValue(e), Plain(w.Value, name => given.GetValueOrDefault(name)))))
            .Select(e =>
            {
                // as the entity grid answers: the named columns and the key, under their own names with a small first letter (there is no column "id")
                return (p["fields"] as JsonArray ?? []).Select(f => (string)f!).Append(id).Distinct().ToDictionary(f => char.ToLowerInvariant(f[0]) + f[1..], f => type.GetProperty(f)!.GetValue(e), StringComparer.Ordinal);
            }).ToList();
    }
}
