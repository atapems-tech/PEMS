using System.Text.Json;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1302 (E1-A7, A11): the tree rule of a model. A lookup of a model to itself marked tree is its parent field:
//   { "slug": "parent", "type": "lookup", "target": "assets.location", "tree": true, "maxDepth": 10 }
// A save whose parent would put the record under itself, or make the chain deeper than maxDepth, is refused on that field (RecordRules.CheckAsync, the rules step of both writes).
// The chain is walked up from the new parent (TreeRules, shared with the tag tree), one row read per level.
public static class RecordTrees
{
    public const int MinDepth = 2;
    public const int MaxDepth = 50;
    public const int DefaultDepth = 10;

    private static readonly TranslatableText Cycle = TranslatableText.Of(("en", "A record cannot sit under itself or under one of its children."), ("fa", "یک رکورد نمی‌تواند زیرِ خودش یا یکی از زیرمجموعه‌هایش قرار گیرد."));

    private static TranslatableText TooDeep(int depth)
        => TranslatableText.Of(("en", $"The tree may be at most {depth} levels deep."), ("fa", $"درخت حداکثر {depth} سطح عمق دارد."));

    /// <summary>The start check: a tree lookup points to its own model.</summary>
    public static IEnumerable<string> Problems(RecordType type)
        => type.Fields.Where(f => f.TreeDepth is not null && f.Target != type.Key)
            .Select(f => $"{(type.IsModel ? "model" : "record-type")} {type.Key}: the tree lookup '{f.Name}' points to '{f.Target}', not to the model itself.");

    /// <summary>The broken tree rule of <paramref name="row"/> (record <paramref name="id"/>, null while new) on <paramref name="parent"/>, as a record rule on that field; null when it fits.</summary>
    internal static async Task<RecordRule?> CheckAsync(PEMSDbContext db, RecordType type, RecordField parent, IReadOnlyDictionary<string, object?> row, int? id, CancellationToken ct)
    {
        var problem = await TreeRules.WouldCycleAsync(id, RecordLookups.Id(row.GetValueOrDefault(parent.Name)),
            async node => RecordLookups.Id((await RecordFields.RowAsync(db, type, node, ct))?.GetValueOrDefault(parent.Name)), parent.TreeDepth!.Value);
        return problem is { } p ? Rule(parent, p) : null;
    }

    /// <summary>The refusal of a tree problem as a record rule on the parent field.</summary>
    public static RecordRule Rule(RecordField parent, TreeProblem problem)
        => new("tree", JsonSerializer.SerializeToNode(problem == TreeProblem.Cycle ? Cycle : TooDeep(parent.TreeDepth ?? DefaultDepth), PemsJson.Options), parent.Name, null, []);
}
