using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1082: the parts of a record where that a folder list needs.
/// <para><c>"$all": [ { ... }, { ... } ]</c>: every group holds, so two <c>exists</c> may stand in one where.</para>
/// <para>On an <c>exists</c>: <c>"department": "DepartmentId"</c> (the member names the reader's department); <c>"onBehalf": { "model": "m.delegation", "giver": "from", "taker": "to", "expr": "..." }</c>
/// (the user columns name somebody who handed their work to the reader, by a row of the model that holds <c>expr</c>); <c>"under": { "member": "tag", "model": "m.tag", "parent": "parent", "id": "param:tagId" }</c>
/// (the member is that row or a row below it in its tree, <c>levels</c> levels in all; <c>owner</c>: only shared rows and the reader's own).</para>
/// <para>SCRUM-1082: a value of the <c>where</c> of an <c>exists</c> may be operators: <c>"status": { "ne": "Completed" }</c>, <c>"due-date": { "lt": "$now" }</c> (eq, ne, gt, gte, lt, lte, in, notIn, null).</para>
/// A part that is not set up keeps no row: it never widens the read.
/// </summary>
public static class RecordWhereGroups
{
    public const string AllKey = "$all";
    public const string Department = "department", OnBehalf = "onBehalf", Under = "under";
    public const int MaxAll = 20, MaxLevels = 10;

    private static readonly Dictionary<string, string> Compare = new(StringComparer.Ordinal) { ["gt"] = ">", ["gte"] = ">=", ["lt"] = "<", ["lte"] = "<=" };

    /// <summary>A value of the <c>where</c> of an <c>exists</c>: a plain value, or operators on the member's column.</summary>
    public static bool MemberShape(JsonNode? value) => value is null or JsonValue || value is JsonObject { Count: > 0 } operators && operators.All(p => p.Key switch
    {
        "eq" or "ne" => p.Value is null or JsonValue,
        "gt" or "gte" or "lt" or "lte" => p.Value is JsonValue,
        "in" or "notIn" => p.Value is JsonArray { Count: > 0 } list && list.All(v => v is JsonValue),
        EntityFilters.IsNull => p.Value is JsonValue on && on.TryGetValue<bool>(out _),
        _ => false,
    });

    /// <summary>The condition of the operators on <paramref name="column"/>; <c>ne</c> and <c>notIn</c> keep an empty value, as the same operators of a where do.</summary>
    public static string MemberCondition(string column, JsonObject operators, Func<object?, string> param)
    {
        object? Plain(JsonNode? node) => node is not JsonValue v ? null : v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<decimal>(out var d) ? d : EntityJson.Str(v) switch { "$now" => DateTime.Now, RecordWhere.Today => DateTime.Today, var text => text };
        string List(JsonNode? node) => string.Join(", ", ((JsonArray)node!).Select(v => param(Plain(v))));
        return string.Join(" AND ", operators.Select(p => p.Key switch
        {
            "eq" => p.Value is null ? $"{column} IS NULL" : $"{column} = {param(Plain(p.Value))}",
            "ne" => p.Value is null ? $"{column} IS NOT NULL" : $"({column} IS NULL OR {column} <> {param(Plain(p.Value))})",
            "in" => $"{column} IN ({List(p.Value)})",
            "notIn" => $"({column} IS NULL OR {column} NOT IN ({List(p.Value)}))",
            EntityFilters.IsNull => p.Value!.GetValue<bool>() ? $"{column} IS NULL" : $"{column} IS NOT NULL",
            _ => $"{column} {Compare[p.Key]} {param(Plain(p.Value))}",
        }));
    }

    public static bool AllShape(JsonNode? node) => node is JsonArray { Count: >= 1 and <= MaxAll } groups && groups.All(g => g is JsonObject o && !o.ContainsKey(RecordWhereWhen.Key) && !o.ContainsKey(AllKey)
        && !o.Any(p => p.Value is JsonObject v && v.ContainsKey(RecordWhere.ByParam)) && RecordWhere.IsWhere(o, requireEntry: true) && !HasOptional(o));

    /// <summary>An optional parameter ("param:x?") may not stand in a group: without a value it would drop the whole list and widen the read.</summary>
    private static bool HasOptional(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => HasOptional(p.Value)),
        JsonArray a => a.Any(HasOptional),
        _ => node is JsonValue && EntityJson.Str(node) is { } text && text.StartsWith(EntityFilters.ParamPrefix, StringComparison.Ordinal) && text.EndsWith(EntityFilters.OptionalParamSuffix, StringComparison.Ordinal),
    };

    public static IEnumerable<JsonObject> Groups(JsonNode? node) => (node as JsonArray ?? []).OfType<JsonObject>();

    /// <summary>The shape of <c>onBehalf</c> and <c>under</c> on an <c>exists</c>.</summary>
    public static bool ExistsShape(JsonObject exists)
    {
        if (exists[OnBehalf] is { } behalf && !(behalf is JsonObject b && b.All(p => CatalogInputs.Of("where.onBehalf").Contains(p.Key)) && RecordSql.IsModelKey(EntityJson.Str(b["model"]), out _, out _)
            && Slug.IsValid(EntityJson.Str(b["giver"])) && Slug.IsValid(EntityJson.Str(b["taker"])) && (b["expr"] is null || RecordWhere.ExprNames(EntityJson.Str(b["expr"])) is not null)
            && new[] { "userId", "employee", Department }.Any(k => exists[k] is not null))) return false;
        return exists[Under] is not { } under || under is JsonObject u && u.All(p => CatalogInputs.Of("where.under").Contains(p.Key)) && EntityJson.Str(u["member"]) is { Length: > 0 } && (u["owner"] is null || Slug.IsValid(EntityJson.Str(u["owner"])))
            && RecordSql.IsModelKey(EntityJson.Str(u["model"]), out _, out _) && Slug.IsValid(EntityJson.Str(u["parent"])) && u["id"] is JsonValue
            && (u["levels"] is null || u["levels"] is JsonValue l && l.TryGetValue<int>(out var n) && n is >= 1 and <= MaxLevels);
    }

    private static string? Column(string modelKey, string? slug)
        => !Slug.IsValid(slug) ? null : ModelAdoptions.TableOf(modelKey) is { } adopted ? adopted.Columns.GetValueOrDefault(slug!) : ModelSql.Name(slug!);

    private static string? IdColumn(string modelKey) => ModelAdoptions.TableOf(modelKey) is { } adopted ? adopted.Columns.GetValueOrDefault("id") : "[id]";

    /// <summary>The condition on the users <c>w_u</c> a user column may name: the reader, or with <c>onBehalf</c> those who handed their work to the reader. Null when it is not set up.</summary>
    public static string? UserCondition(JsonObject exists, string userName, Func<object?, string> param)
    {
        if (exists[OnBehalf] is not JsonObject behalf) return $"w_u.[UserName] = {param(userName)}";
        if (EntityJson.Str(behalf["model"]) is not { } model || !RecordSql.IsModelKey(model, out _, out _) || Column(model, EntityJson.Str(behalf["giver"])) is not { } giver || Column(model, EntityJson.Str(behalf["taker"])) is not { } taker) return null;
        var held = "";
        if (EntityJson.Str(behalf["expr"]) is { } text)
        {
            if (!ExpressionCompiler.TryCompile(text, out var compiled, out _, ["row"])) return null;
            try { held = " AND (" + compiled.ToSql(n => Column(model, n) is { } c ? ("w_d." + c, false) : null, DateTime.Now).Item1 + ")"; }
            catch (ExpressionException) { return null; }
        }
        return $"w_u.[Id] IN (SELECT w_d.{giver} FROM {RecordSql.Quoted(model)} w_d WHERE w_d.{taker} IN (SELECT w_t.[Id] FROM [AspNetUsers] w_t WHERE w_t.[UserName] = {param(userName)}){held})";
    }

    /// <summary>
    /// The condition of <c>under</c> on the member column <paramref name="member"/>: the row <c>id</c> of the tree or one below it, over active rows only and, with <c>owner</c>, over the rows
    /// that belong to nobody or to the reader. "1 = 0" when it is not set up or the id is no whole number.
    /// </summary>
    public static string UnderCondition(JsonObject under, string member, string? userName, Func<object?, string> param)
    {
        if (EntityJson.Str(under["model"]) is not { } model || !RecordSql.IsModelKey(model, out _, out _) || Column(model, EntityJson.Str(under["parent"])) is not { } parent || IdColumn(model) is not { } id) return "1 = 0";
        if (!int.TryParse(EntityJson.Str(under["id"]) ?? under["id"]?.ToJsonString(), NumberStyles.None, CultureInfo.InvariantCulture, out var root)) return "1 = 0";
        string? owner = null, me = null;
        if (under["owner"] is not null)
        {
            if (Column(model, EntityJson.Str(under["owner"])) is not { } ownerColumn) return "1 = 0";
            owner = ownerColumn;
            me = userName is null ? null : param(userName);
        }
        var active = Column(model, "is-active");
        var levels = under["levels"] is JsonValue l && l.TryGetValue<int>(out var n) ? Math.Clamp(n, 1, MaxLevels) : 4;
        var table = RecordSql.Quoted(model);
        var node = param(root);
        string Seen(string alias) => (active is null ? "" : $" AND {(active.StartsWith('[') ? alias + "." : "")}{active} = 1")
            + (owner is null ? "" : $" AND ({alias}.{owner} IS NULL{(me is null ? "" : $" OR {alias}.{owner} IN (SELECT w_o.[Id] FROM [AspNetUsers] w_o WHERE w_o.[UserName] = {me})")})");
        // one more level each time: the node, the rows whose parent is the node, whose parent's parent is the node, ... (a recursive query may not stand inside an EXISTS)
        var level = $"SELECT w_t0.{id} FROM {table} w_t0 WHERE w_t0.{id} = {node}{Seen("w_t0")}";
        var branches = new List<string>();
        for (var i = 1; i <= levels; i++)
        {
            branches.Add($"{member} IN ({level})");
            level = $"SELECT w_t{i}.{id} FROM {table} w_t{i} WHERE w_t{i}.{parent} IN ({level}){Seen("w_t" + i.ToString(CultureInfo.InvariantCulture))}";
        }
        return "(" + string.Join(" OR ", branches) + ")";
    }
}
