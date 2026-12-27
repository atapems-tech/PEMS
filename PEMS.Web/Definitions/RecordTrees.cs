using System.Text.Json;
using PEMS.Application.Common;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// the tree rule of a model. A lookup of a model to itself marked tree is its parent field:
//   { "slug": "parent", "type": "lookup", "target": "assets.location", "tree": true, "maxDepth": 10 }
// A save whose parent would put the record under itself, or make the chain (with the moved record's own subtree) deeper than maxDepth, is refused on that field
// (RecordRules.CheckAsync, the rules step of both writes). The chain is walked up from the new parent (TreeRules, shared with the tag tree), one row read per
// level.
public static class RecordTrees
{
    public const int MinDepth = 2;
    public const int MaxDepth = 50;
    public const int DefaultDepth = 10;

    private static readonly TranslatableText Cycle = Msg("This choice makes a loop: "
        + "the chosen parent sits under this record.", "این انتخاب باعث یک حلقه در ساختار درختی می‌شود: والد انتخاب‌شده زیرمجموعه‌ی همین رکورد است.");

    private static readonly TranslatableText Itself = Msg("A record cannot be its own parent.", "یک رکورد نمی‌تواند والد خودش باشد.");

    private static TranslatableText TooDeep(int depth)
        => Msg($"The tree may be at most {depth} levels deep.", $"درخت حداکثر {depth} سطح عمق دارد.");

    /// <summary>The start check: a tree lookup points to its own model.</summary>
    public static IEnumerable<string> Problems(RecordType type)
        => type.Fields.Where(f => f.TreeDepth is not null && f.Target != type.Key)
            .Select(f => $"{(type.IsModel ? "model" : "record-type")} {type.Key}: the tree lookup '{f.Name}' points to '{f.Target}', not to the model itself.");

    /// <summary>The broken tree rule of <paramref name="row"/> (record <paramref name="id"/>, null while new) on <paramref name="parent"/>, as a record rule on
    /// that field; null when it fits.</summary>
    internal static async Task<RecordRule?> CheckAsync(PEMSDbContext db, RecordType type, RecordField parent, IReadOnlyDictionary<string, object?> row, int? id,
        CancellationToken ct)
    {
        var newParent = RecordLookups.Id(row.GetValueOrDefault(parent.Name));
        // a record that moves takes its children along, so the height of its subtree counts, not only its own level
        var below = id is int self && newParent is not null
            ? await TreeRules.HeightAsync(self, level => ChildrenAsync(db, type, parent, level, ct), parent.TreeDepth!.Value) : 1;
        var problem = await TreeRules.WouldCycleAsync(id, newParent,
            async node => RecordLookups.Id((await RecordFields.RowAsync(db, type, node, ct))?.GetValueOrDefault(parent.Name)), parent.TreeDepth!.Value, below);
        return problem is { } p ? Rule(parent, p, own: id is not null && id == newParent) : null;
    }

    /// <summary>The ids of the rows whose <paramref name="parent"/> is one of <paramref name="level"/>, read in parts of <see cref="ChunkSize"/> ids.</summary>
    private static async ValueTask<IReadOnlyList<int>> ChildrenAsync(PEMSDbContext db, RecordType type, RecordField parent, IReadOnlyList<int> level,
        CancellationToken ct)
    {
        var found = new List<int>();
        foreach (var chunk in level.Chunk(ChunkSize))
        {
            var sql = $"SELECT {RecordSql.Sys(type, "id")} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, parent.Name)} IN "
                + $"({RecordDb.Marks(chunk)});";
            foreach (var child in await RecordDb.RowsAsync(db, sql, chunk.Select(n => (object?)n).ToList(), ["id"], ct))
                if (RecordLookups.Id(child.GetValueOrDefault("id")) is int childId) found.Add(childId);
        }
        return found;
    }

    /// <summary>The parent of every row of a model whose <paramref name="lookup"/> points to the model itself, by the id of the row.</summary>
    public static async Task<Dictionary<int, int?>> ParentsAsync(IServiceProvider services, RecordType type, string lookup, bool activeOnly,
        CancellationToken ct)
    {
        if (type.Field(lookup) is not { Type: "lookup" } field || field.Target != type.Key)
            throw new GridQueryException($"'{lookup}' is not a lookup of {type.Key} to itself.");
        var active = activeOnly ? $" WHERE {RecordSql.Sys(type, "is-active")} = 1" : "";
        var sql = $"SELECT {RecordSql.Sys(type, "id")} AS [k], {RecordSql.Column(type, lookup)} AS [p] FROM {RecordSql.Quoted(type.Key)}{active};";
        var parents = new Dictionary<int, int?>();
        foreach (var row in await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), sql, [], ["k", "p"], ct))
            if (RecordLookups.Id(row["k"]) is { } id) parents[id] = RecordLookups.Id(row["p"]);
        return parents;
    }

    private const int ChunkSize = 1000;

    /// <summary>The refusal of a tree problem as a record rule on the parent field.</summary>
    public static RecordRule Rule(RecordField parent, TreeProblem problem, bool own = false)
        => new("tree", JsonSerializer.SerializeToNode(own ? Itself : problem == TreeProblem.Cycle ? Cycle
            : TooDeep(parent.TreeDepth ?? DefaultDepth), PemsJson.Options), parent.Name, null, []);
}
