using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// A where part over a tree: a model with a lookup to itself.
/// <list type="bullet">
/// <item><c>"class": { "tree": { "of": "param:class?", "side": "up", "orEmpty": true } }</c>: the lookup <c>class</c> holds the node or one of its ancestors in the tree of the model it points to;</item>
/// <item><c>"id": { "tree": { "of": "param:id", "side": "all" } }</c>: the row itself stands in the tree, here the whole tree of the node.</item>
/// </list>
/// <c>side</c> is <c>up</c> (the node and its ancestors, the default), <c>down</c> (the node and what is under it), <c>all</c>, or <c>loop</c> (without <c>of</c>: the rows whose chain of parents never
/// ends). <c>model</c> names another tree than the one the field points to, <c>parent</c> the lookup when the model has more than one to itself. <c>active</c> walks active rows only, <c>orEmpty</c>
/// keeps the rows with an empty field too. <c>of</c> is an id, a parameter, or the field of a row another where finds:
/// <c>{ "recordType": "shop.product", "field": "category", "where": { "id": "param:id" }, "optional": true }</c>; without a value an optional <c>of</c> drops the condition and any other reads no row.
/// The tree is read once per read (<see cref="ResolveAsync"/>), which leaves the ids; an entry that is not resolved reads no row, so the part never widens a read.
/// </summary>
public static class RecordTreeWhere
{
    public const string Key = "tree";
    private const string Ids = "ids", OrEmpty = "orEmpty", Of = "of", Side = "side", Model = "model", Parent = "parent", Active = "active", Loop = "loop";
    private static readonly CatalogInputs Known = CatalogInputs.Of("where.tree"), RowField = CatalogInputs.Of("where.tree.of");

    /// <summary>The operand of <see cref="Key"/> as a definition writes it.</summary>
    public static bool IsShape(JsonNode? operand)
        => Known.Fit(operand) is { } tree && EntityJson.Str(tree[Side] ?? "up") is "up" or "down" or "all" or Loop
           && (IsLoop(tree) ? tree[Of] is null : tree[Of] is JsonValue || IsRowField(tree[Of]))
           && (tree[Model] is null || IsModelName(tree[Model]) || RecordEntityLookups.EntityName(EntityJson.Str(tree[Model])) is not null)
           && (tree[Parent] is null || RecordSql.IsName(EntityJson.Str(tree[Parent]))) && IsFlag(tree[OrEmpty]) && IsFlag(tree[Active]);

    private static bool IsLoop(JsonObject tree) => EntityJson.Str(tree[Side]) == Loop;

    private static bool IsFlag(JsonNode? node) => node is null || IsYesNo(node);

    /// <summary>The form of <c>of</c> that names the field of a row: a model, one of its fields, the where that finds the row (never a tree again) and optional.</summary>
    private static bool IsRowField(JsonNode? of)
        => RowField.Fit(of) is { } row && IsModelName(row["recordType"]) && RecordSql.IsName(EntityJson.Str(row["field"])) && IsFlag(row["optional"])
           && row["where"] is JsonObject { Count: > 0 } where && !Has(where) && RecordWhere.IsWhere(where, requireEntry: true);

    /// <summary>Whether a where has an entry of this part at its top level.</summary>
    public static bool Has(JsonObject where) => where.Any(w => (w.Value as JsonObject)?[Key] is JsonObject);

    /// <summary>The where with each entry of this part resolved to its ids, or left out when its optional node has no value.</summary>
    public static async Task<JsonObject> ResolveAsync(IServiceProvider services, RecordType type, JsonObject where, Func<string, string?>? parameter, CancellationToken ct)
    {
        var resolved = new JsonObject();
        foreach (var (name, value) in where)
            if (value is not JsonObject { Count: 1 } entry || entry[Key] is not JsonObject tree) resolved[name] = value?.DeepClone();
            else if (await IdsAsync(services, type, name, tree, parameter, ct) is { } ids)
                resolved[name] = new JsonObject { [Key] = new JsonObject { [Ids] = new JsonArray([.. ids.Order().Select(i => (JsonNode)i)]), [OrEmpty] = ids.Count > 0 && On(tree[OrEmpty]) } };
        return resolved;
    }

    /// <summary>The ids an entry keeps; null when the condition is dropped.</summary>
    private static async Task<IReadOnlyList<int>?> IdsAsync(IServiceProvider services, RecordType type, string name, JsonObject tree, Func<string, string?>? parameter, CancellationToken ct)
    {
        if (!IsShape(tree)) return [];
        var (node, optional) = IsLoop(tree) ? (null, false) : await NodeAsync(services, tree[Of]!, parameter, ct);
        if (!IsLoop(tree) && node is null) return optional ? null : [];
        if (await TreeAsync(services, type, name, EntityJson.Str(tree[Model]), ct) is not { } owner || Lookup(owner, EntityJson.Str(tree[Parent])) is not { } parent) return [];
        var parents = await RecordTrees.ParentsAsync(services, owner, parent, On(tree[Active]), ct);
        return EntityJson.Str(tree[Side]) switch
        {
            Loop => TreeWalk.Loops(parents),
            "all" => TreeWalk.All(parents, node!.Value),
            "down" => TreeWalk.Down(parents, node!.Value),
            _ => TreeWalk.Up(parents, node!.Value),
        };
    }

    /// <summary>The model whose tree is walked: the named one, the model itself for its <c>id</c>, else the one the lookup points to.</summary>
    private static async Task<RecordType?> TreeAsync(IServiceProvider services, RecordType type, string name, string? named, CancellationToken ct)
    {
        var target = named ?? (name == "id" ? type.Key : type.Field(name)?.Target);
        var types = services.GetRequiredService<RecordTypeRegistry>();
        if (target == type.Key) return type;
        return RecordEntityLookups.EntityName(target) is { } entity ? (await types.ModelsAsync(ct)).FirstOrDefault(m => m.Adopt?.Entity == entity) : await types.GetAsync(target, ct);
    }

    /// <summary>The lookup of the model to itself that makes the tree: the named one, else the only one.</summary>
    private static string? Lookup(RecordType owner, string? named)
        => owner.Fields.Where(f => f.Type == "lookup" && f.Target == owner.Key && (named is null || f.Name == named)).Select(f => f.Name).ToList() is [var one] ? one : null;

    private static async Task<(int? Node, bool Optional)> NodeAsync(IServiceProvider services, JsonNode of, Func<string, string?>? parameter, CancellationToken ct)
    {
        if (of is JsonObject row) return (await HeldAsync(services, row, parameter, ct), On(row["optional"]));
        if (WhereWords.ParamOf(of) is not { } asked) return (RecordLookups.Id(EntityJson.Show(of)), false);
        var given = parameter?.Invoke(asked.Name)?.Trim();
        return (RecordLookups.Id(given), asked.Optional && string.IsNullOrEmpty(given));
    }

    /// <summary>The value of the field of the first row the form names; null when no row holds the where or its field is empty. The value only narrows the list and is shown nowhere.</summary>
    private static async Task<int?> HeldAsync(IServiceProvider services, JsonObject of, Func<string, string?>? parameter, CancellationToken ct)
    {
        var field = EntityJson.Str(of["field"])!;
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(of["recordType"]), ct) is not { } type || RecordFields.Of(type, field) is null) return null;
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        await filter.WhereAsync(services, (JsonObject)of["where"]!.DeepClone(), parameter, null, ct);
        var sql = $"SELECT TOP (1) {RecordSql.Column(type, field)} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {RecordSql.Sys(type, "id")};";
        var rows = await RecordDb.RowsAsync(services.GetRequiredService<PEMSDbContext>(), sql, parameters, ["node"], ct);
        return rows.Count == 0 ? null : RecordLookups.Id(rows[0]["node"]);
    }

    /// <summary>The condition of a resolved entry on <paramref name="column"/>; "1 = 0" for an entry that was not resolved.</summary>
    public static string Sql(string column, JsonObject tree)
    {
        var ids = (tree[Ids] as JsonArray ?? []).Select(WholeNumber).OfType<int>().Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        var ways = new List<string>();
        if (tree[Ids] is JsonArray && On(tree[OrEmpty])) ways.Add($"{column} IS NULL");
        if (ids.Count > 0) ways.Add($"{column} IN ({string.Join(", ", ids)})");
        return ways.Count switch { 0 => "1 = 0", 1 => ways[0], _ => $"({string.Join(" OR ", ways)})" };
    }
}
