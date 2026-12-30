using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The path of a row of a tree model (a model with a tree lookup to itself, <see cref="RecordTrees"/>): the label of the row and of its ancestors,
/// root first.</summary>
public static class RecordLookupPaths
{
    public const string Property = "path";
    public const string DefaultSeparator = " / ";
    private const string Own = "own";
    public const int MaxSeparator = 8;
    private const int ChunkSize = 1000;

    private const string Shape = "path is true, or { separator (1 to 8 characters), own }: the label of the row and of its ancestors, root first; the lookup "
        + "names a plain label and no columns or visibleAs.";

    /// <summary>Whether the lookup (or the options source) asks for a path.</summary>
    public static bool IsPath(JsonNode? node) => node is JsonObject || (On(node));

    public static string Separator(JsonNode? node) => node is JsonObject o && Str(o["separator"]) is { Length: > 0 } s ? s : DefaultSeparator;

    /// <summary>The shown path of a row: with <c>own</c> its own label stands first.</summary>
    public static string? Shown(JsonNode? path, IReadOnlyDictionary<int, (int? Parent, string Text)> nodes, int id, int maxDepth)
        => Path(nodes, id, Separator(path), maxDepth) is not { } text ? null : On((path as JsonObject)?[Own]) ? $"{nodes[id].Text} {text}" : text;

    private static bool IsShape(JsonNode node)
        => IsYesNo(node) || node is JsonObject o && o.All(p => p.Key is "separator" or Own)
            && (o[Own] is null || IsYesNo(o[Own]))
            && (o["separator"] is null || Str(o["separator"]) is { Length: > 0 and <= MaxSeparator });

    public static void Check(JsonObject lookup, int index, List<DefinitionFieldError> errors)
    {
        if (lookup[Property] is not { } node) return;
        if (!IsShape(node) || lookup["columns"] is not null || lookup["visibleAs"] is not null || Str(lookup["label"]) is not { } label
            || EntityLabel.IsTemplate(label))
            errors.Add(new($"/lookups/{index}/path", "wrong-lookup", "Def_Err_Type", Shape));
    }

    public static void CheckOptions(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Property] is not { } node) return;
        if (!IsShape(node) || EntityLabel.IsTemplate(Str(parameters["label"])) || EntityLabel.IsTemplate(Str(parameters["value"])))
            errors.WrongType("/path", "path is true, or { separator (1 to 8 characters), own }, on the options of a tree model: a plain value and label.");
    }

    /// <summary>The tree lookup of a model to itself, or null when it has none.</summary>
    public static RecordField? ParentOf(RecordModel type) => type.Fields.FirstOrDefault(f => f.TreeDepth is not null && f.Target == type.Key);

    /// <summary>The path of <paramref name="id"/> over <paramref name="nodes"/> (id to parent and label): root first, ended by a missing ancestor, a cycle or
    /// <paramref name="maxDepth"/> levels.</summary>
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
    internal static async Task<RecordModel?> TargetAsync(IServiceProvider services, RecordModel type, string? field, CancellationToken ct)
        => field == "id" ? type
            : type.Field(field) is { Type: "lookup" } source ? await services.GetRequiredService<RecordModelRegistry>().GetAsync(source.Target, ct) : null;

    internal static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject lookup, string column, string label,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var fieldName = Str(lookup["field"]);
        var source = type.Field(fieldName);
        var target = await TargetAsync(services, type, fieldName, ct);
        if (target is null || ParentOf(target) is not { } parent || label.Length == 0 || RecordFields.Of(target, label) is null)
            throw new GridQueryException($"The lookup '{column}' is not set up.");
        // or under the permission the lookup names
        var seen = await RecordAccess.ReaderAsync(services, target, Str(lookup[RecordAccess.Permission]), roles, ct);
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
                    var inList = RecordDb.Marks(chunk);
                    var visible = RecordRowAccess.AndCondition(target, roles, userName, p);
                    var id = RecordSql.Column(target, "id");
                    var sql = $"SELECT {id}, {RecordFields.Shown(target, label, culture)}, {RecordSql.Column(target, parent.Name)} FROM "
                        + $"{RecordSql.Quoted(target.Key)} WHERE {id} IN ({inList}){visible};";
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

    /// <summary>The options of a tree model labelled by their path: the rows of <paramref name="filterSql"/> (at most <paramref name="max"/>), each with the
    /// path of its label among the rows read, in the order of the path.</summary>
    internal static async Task<List<FieldOption>> OptionsAsync(PEMSDbContext db, RecordModel type, RecordField parent, string value, string label,
        string filterSql, List<object?> parameters,
        JsonNode path, string culture, int max, CancellationToken ct)
    {
        var id = RecordSql.Column(type, "id");
        var sql = $"SELECT TOP ({max}) {id}, {RecordSql.Column(type, value)}, {RecordFields.Shown(type, label, culture)}, "
            + $"{RecordSql.Column(type, parent.Name)} FROM {RecordSql.Quoted(type.Key)}{filterSql} ORDER BY 1;";   // the id by its place: the value may be the same column
        var read = await RecordDb.RowsAsync(db, sql, parameters, ["id", "value", "label", "parent"], ct);
        var nodes = new Dictionary<int, (int? Parent, string Text)>();
        foreach (var row in read)
            if (RecordLookups.Id(row.GetValueOrDefault("id")) is int nodeId)
                nodes[nodeId] = (RecordLookups.Id(row.GetValueOrDefault("parent")), EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault("label"))));
        var depth = parent.TreeDepth ?? RecordTrees.DefaultDepth;
        return read.Select(row => (Value: EntityJson.Show(row.GetValueOrDefault("value")), Text: RecordLookups.Id(row.GetValueOrDefault("id")) is int rowId
            ? Shown(path, nodes, rowId, depth) ?? "" : ""))
            .OrderBy(o => o.Text, StringComparer.CurrentCulture)
            .Select(o => new FieldOption { Value = o.Value, Label = TranslatableText.Literal(o.Text) }).ToList();
    }

    /// <summary>The found options of a searched field (<see cref="OptionSearch"/>): the rows by their own label, each shown with its path, whose ancestors are
    /// read for these rows only.</summary>
    internal static async Task<IReadOnlyList<FieldOption>> FoundAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonNode path,
        string value,
        string label, string filterSql,
        List<object?> parameters, DataSourceRequest request, int max, CancellationToken ct)
    {
        var id = RecordSql.Column(type, "id");
        var sql = $"SELECT TOP ({max}) {id}, {RecordSql.Column(type, value)} FROM {RecordSql.Quoted(type.Key)}{filterSql} ORDER BY "
            + $"{RecordFields.Shown(type, label, request.Culture)}, 1;";   // the id by its place: the value may be the same column
        var rows = await RecordDb.RowsAsync(db, sql, parameters, ["id", "value"], ct);
        var lookup = new JsonObject { ["field"] = "id", [Property] = path.DeepClone(),
            [RecordAccess.Permission] = request.Parameters.GetValueOrDefault(RecordAccess.Permission) };
        await ApplyAsync(services, db, type, lookup, "text", label, rows, request.Roles, request.UserName, request.Culture, ct);
        return rows.Select(r => new FieldOption { Value = EntityJson.Show(r["value"]), Label = TranslatableText.Literal(EntityJson.Show(r["text"])) }).ToList();
    }
}
