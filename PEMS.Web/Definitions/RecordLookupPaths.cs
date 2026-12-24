using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the path of a row of a tree model (a model with a tree lookup to itself, <see cref="RecordTrees"/>): the label of the row and of its ancestors, root first.
/// A lookup of a record grid: <c>{ "name": "locationPath", "field": "location", "label": "code", "path": true }</c> (or <c>"path": { "separator": " > " }</c>); <c>field</c> is a lookup to
/// the tree model, or <c>id</c> in a grid of the tree model itself. One read per level of the tree for the page's rows, under the target's read right and row access (a row the reader may
/// not see ends the path). SCRUM-1385: <c>"own": true</c> in the object form puts the label of the row itself before the path ("A3 A1 / A2 / A3"). The options of a tree model: <c>"path": true</c> on a <c>record-options</c> source labels each option with its path among the options read and orders them by it.
/// </summary>
public static class RecordLookupPaths
{
    public const string Property = "path";
    public const string DefaultSeparator = " / ";
    private const string Own = "own";
    public const int MaxSeparator = 8;
    private const int ChunkSize = 1000;

    private const string Shape = "path is true, or { separator (1 to 8 characters), own }: the label of the row and of its ancestors, root first; the lookup names a plain label and no columns or visibleAs.";

    /// <summary>Whether the lookup (or the options source) asks for a path.</summary>
    public static bool IsPath(JsonNode? node) => node is JsonObject || (node is JsonValue v && v.TryGetValue<bool>(out var on) && on);

    /// <summary>The separator the path is joined with.</summary>
    public static string Separator(JsonNode? node) => node is JsonObject o && EntityJson.Str(o["separator"]) is { Length: > 0 } s ? s : DefaultSeparator;

    /// <summary>The shown path of a row: with <c>own</c> its own label stands first.</summary>
    internal static string? Shown(JsonNode? path, IReadOnlyDictionary<int, (int? Parent, string Text)> nodes, int id, int maxDepth)
        => Path(nodes, id, Separator(path), maxDepth) is not { } text ? null : (path as JsonObject)?[Own] is JsonValue v && v.TryGetValue<bool>(out var own) && own ? $"{nodes[id].Text} {text}" : text;

    private static bool IsShape(JsonNode node)
        => node is JsonValue v ? v.TryGetValue<bool>(out _) : node is JsonObject o && o.All(p => p.Key is "separator" or Own) && (o[Own] is null || o[Own] is JsonValue own && own.TryGetValue<bool>(out _)) && (o["separator"] is null || EntityJson.Str(o["separator"]) is { Length: > 0 and <= MaxSeparator });

    /// <summary>The check of <c>path</c> on one lookup of a record grid.</summary>
    public static void Check(JsonObject lookup, int index, List<DefinitionFieldError> errors)
    {
        if (lookup[Property] is not { } node) return;
        if (!IsShape(node) || lookup["columns"] is not null || lookup["visibleAs"] is not null || EntityJson.Str(lookup["label"]) is not { } label || EntityLabel.IsTemplate(label))
            errors.Add(new($"/lookups/{index}/path", "wrong-lookup", "Def_Err_Type", Shape));
    }

    /// <summary>The check of <c>path</c> on an options source.</summary>
    public static void CheckOptions(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Property] is not { } node) return;
        if (!IsShape(node) || EntityLabel.IsTemplate(EntityJson.Str(parameters["label"])) || EntityLabel.IsTemplate(EntityJson.Str(parameters["value"])) || parameters["distinct"] is not null)
            errors.Add(new("/path", "wrong-type", "Def_Err_Type", "path is true, or { separator (1 to 8 characters), own }, on the options of a tree model: a plain value and label, no distinct."));
    }

    /// <summary>The tree lookup of a model to itself, or null when it has none.</summary>
    public static RecordField? ParentOf(RecordType type) => type.Fields.FirstOrDefault(f => f.TreeDepth is not null && f.Target == type.Key);

    /// <summary>The path of <paramref name="id"/> over <paramref name="nodes"/> (id to parent and label): root first, ended by a missing ancestor, a cycle or <paramref name="maxDepth"/> levels.</summary>
    public static string? Path(IReadOnlyDictionary<int, (int? Parent, string Text)> nodes, int id, string separator, int maxDepth)
    {
        if (!nodes.TryGetValue(id, out var node)) return null;
        var parts = new List<string> { node.Text };
        var seen = new HashSet<int> { id };
        var cursor = node.Parent;
        while (cursor is int up && parts.Count < maxDepth && seen.Add(up) && nodes.TryGetValue(up, out var parent))
        {
            parts.Insert(0, parent.Text);
            cursor = parent.Parent;
        }
        return string.Join(separator, parts);
    }

    /// <summary>The model a path lookup reads: the grid's own for <c>id</c>, else the one the lookup field points to; null when it points to none.</summary>
    internal static async Task<RecordType?> TargetAsync(IServiceProvider services, RecordType type, string? field, CancellationToken ct)
        => field == "id" ? type
            : type.Field(field) is { Type: "lookup" } source && RecordEntityLookups.EntityName(source.Target) is null ? await services.GetRequiredService<RecordTypeRegistry>().GetAsync(source.Target, ct) : null;

    /// <summary>Fills the column of one path lookup on <paramref name="rows"/>.</summary>
    internal static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonObject lookup, string column, string label,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var fieldName = EntityJson.Str(lookup["field"]);
        var source = type.Field(fieldName);
        var target = await TargetAsync(services, type, fieldName, ct);
        if (target is null || ParentOf(target) is not { } parent || label.Length == 0 || RecordFields.Of(target, label) is null) throw new GridQueryException($"The lookup '{column}' is not set up.");
        var seen = await RecordAccess.ReaderAsync(services, target, EntityJson.Str(lookup[RecordAccess.Permission]), roles, ct);   // SCRUM-1364: or under the permission the lookup names
        target = seen ?? target;
        var key = fieldName == "id" ? "id" : source!.Name;
        var depth = parent.TreeDepth ?? RecordTrees.DefaultDepth;
        var nodes = new Dictionary<int, (int? Parent, string Text)>();
        if (seen is not null && target.Field(label)?.CanRead(roles) != false)
        {
            var level = rows.Select(r => RecordLookups.Id(r.GetValueOrDefault(key))).OfType<int>().Distinct().ToList();
            for (var i = 0; level.Count > 0 && i < depth; i++)
            {
                var next = new HashSet<int>();
                foreach (var chunk in level.Chunk(ChunkSize))
                {
                    var p = chunk.Cast<object?>().ToList();
                    var inList = string.Join(", ", chunk.Select((_, n) => "@p" + n.ToString(CultureInfo.InvariantCulture)));
                    var visible = RecordRowAccess.Condition(target, roles, userName, v => { p.Add(v); return "@p" + (p.Count - 1).ToString(CultureInfo.InvariantCulture); }) is { } rc ? " AND " + rc : "";
                    var id = RecordSql.Sys(target, "id");
                    var sql = $"SELECT {id}, {RecordFields.Shown(target, label, culture)}, {RecordSql.Column(target, parent.Name)} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({inList}){visible};";
                    foreach (var found in await RecordDb.RowsAsync(db, sql, p, ["id", "label", "parent"], ct))
                    {
                        if (RecordLookups.Id(found.GetValueOrDefault("id")) is not int nodeId) continue;
                        var up = RecordLookups.Id(found.GetValueOrDefault("parent"));
                        nodes[nodeId] = (up, EntityJson.Show(RecordValues.Shown(found.GetValueOrDefault("label"))));
                        if (up is int upId) next.Add(upId);
                    }
                }
                level = next.Where(n => !nodes.ContainsKey(n)).ToList();
            }
        }
        foreach (var row in rows) row[column] = RecordLookups.Id(row.GetValueOrDefault(key)) is int rowId ? Shown(lookup[Property], nodes, rowId, depth) : null;
    }

    /// <summary>
    /// The options of a tree model labelled by their path: the rows of <paramref name="filterSql"/> (at most <paramref name="max"/>), each with the path of its label among the rows read,
    /// in the order of the path.
    /// </summary>
    internal static async Task<List<FieldOption>> OptionsAsync(PEMSDbContext db, RecordType type, RecordField parent, string value, string label, string filterSql, List<object?> parameters,
        JsonNode path, string culture, int max, CancellationToken ct)
    {
        var id = RecordSql.Sys(type, "id");
        var sql = $"SELECT TOP ({max}) {id}, {RecordSql.Column(type, value)}, {RecordFields.Shown(type, label, culture)}, {RecordSql.Column(type, parent.Name)} FROM {RecordSql.Quoted(type.Key)}{filterSql} ORDER BY {id};";
        var read = await RecordDb.RowsAsync(db, sql, parameters, ["id", "value", "label", "parent"], ct);
        var nodes = new Dictionary<int, (int? Parent, string Text)>();
        foreach (var row in read)
            if (RecordLookups.Id(row.GetValueOrDefault("id")) is int nodeId) nodes[nodeId] = (RecordLookups.Id(row.GetValueOrDefault("parent")), EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault("label"))));
        var depth = parent.TreeDepth ?? RecordTrees.DefaultDepth;
        return read.Select(row => (Value: EntityJson.Show(row.GetValueOrDefault("value")), Text: RecordLookups.Id(row.GetValueOrDefault("id")) is int rowId ? Shown(path, nodes, rowId, depth) ?? "" : ""))
            .OrderBy(o => o.Text, StringComparer.CurrentCulture)
            .Select(o => new FieldOption { Value = o.Value, Label = TranslatableText.Literal(o.Text) }).ToList();
    }

    /// <summary>SCRUM-1384: the found options of a searched field (<see cref="OptionSearch"/>): the rows by their own label, each shown with its path, whose ancestors are read for these rows only.</summary>
    internal static async Task<IReadOnlyList<FieldOption>> FoundAsync(IServiceProvider services, PEMSDbContext db, RecordType type, JsonNode path, string value, string label, string filterSql,
        List<object?> parameters, DataSourceRequest request, int max, CancellationToken ct)
    {
        var id = RecordSql.Sys(type, "id");
        var sql = $"SELECT TOP ({max}) {id}, {RecordSql.Column(type, value)} FROM {RecordSql.Quoted(type.Key)}{filterSql} ORDER BY {RecordFields.Shown(type, label, request.Culture)}, {id};";
        var rows = await RecordDb.RowsAsync(db, sql, parameters, ["id", "value"], ct);
        var lookup = new JsonObject { ["field"] = "id", [Property] = path.DeepClone(), [RecordAccess.Permission] = request.Parameters.GetValueOrDefault(RecordAccess.Permission) };
        await ApplyAsync(services, db, type, lookup, "text", label, rows, request.Roles, request.UserName, request.Culture, ct);
        return rows.Select(r => new FieldOption { Value = EntityJson.Show(r["value"]), Label = TranslatableText.Literal(EntityJson.Show(r["text"])) }).ToList();
    }
}
