using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>The parts of a record where that a folder list needs. <c>"$all": [ {... }, {... } ]</c>: every group holds, so two <c>exists</c> may stand in one
/// where.</summary>
public static class RecordWhereGroups
{
    public const string AllKey = "$all";
    public const string Department = "department", OnBehalf = "onBehalf", Under = "under";
    public const int MaxAll = 20;

    private const int Levels = 4;

    public static bool AllShape(JsonNode? node) => node is JsonArray { Count: >= 1 and <= MaxAll } groups
        && groups.All(g => g is JsonObject o && !o.ContainsKey(RecordWhereWhen.Key) && !o.ContainsKey(AllKey)
        && !o.Any(p => p.Value is JsonObject v && v.ContainsKey(RecordWhere.ByParam)) && RecordWhere.IsWhere(o, requireEntry: true) && !HasOptional(o));

    private static bool HasOptional(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => HasOptional(p.Value)),
        JsonArray a => a.Any(HasOptional),
        _ => node is JsonValue && Str(node) is { } text && text.StartsWith(WhereWords.ParamPrefix, StringComparison.Ordinal)
            && text.EndsWith(WhereWords.OptionalParamSuffix, StringComparison.Ordinal),
    };

    public static bool ExistsShape(JsonObject exists)
    {
        if (exists[OnBehalf] is { } behalf
            && !(behalf is JsonObject b && b.All(p => CatalogInputs.Of("where.onBehalf").Contains(p.Key)) && IsModelName(b["model"])
            && Slug.IsValid(Str(b["giver"])) && Slug.IsValid(Str(b["taker"])) && (b["expr"] is null || RecordWhere.ExprNames(Str(b["expr"])) is not null)
            && new[] { "userId", "employee", Department }.Any(k => exists[k] is not null))) return false;
        return exists[Under] is not { } under || under is JsonObject u && u.All(p => CatalogInputs.Of("where.under").Contains(p.Key))
            && Str(u["member"]) is { Length: > 0 } && (u["owner"] is null || Slug.IsValid(Str(u["owner"])))
            && IsModelName(u["model"]) && Slug.IsValid(Str(u["parent"])) && u["id"] is JsonValue;
    }

    /// <summary>The condition on the users <c>w_u</c> a user column may name: the reader, or with <c>onBehalf</c> those who handed their work to the reader.
    /// Null when it is not set up.</summary>
    public static string? UserCondition(JsonObject exists, string userName, Func<object?, string> param)
    {
        if (exists[OnBehalf] is not JsonObject behalf) return $"w_u.[UserName] = {param(userName)}";
        if (Str(behalf["model"]) is not { } model || !RecordSql.IsModel(model) || LookupTargets.Column(model, Str(behalf["giver"])) is not { } giver
            || LookupTargets.Column(model, Str(behalf["taker"])) is not { } taker)
            return null;
        var held = "";
        if (Str(behalf["expr"]) is { } text)
        {
            if (!ExpressionCompiler.TryCompile(text, out var compiled, out _, ["row"])) return null;
            try { held = " AND (" + compiled.ToSql(n => LookupTargets.Column(model, n) is { } c ? (Read("w_d." + c, n), false) : null, Clock.Now).Item1 + ")"; }
            catch (ExpressionException broken) { BrokenConditions.Told(broken); return null; }
        }
        return $"w_u.[Id] IN (SELECT w_d.{giver} FROM {RecordSql.Quoted(model)} w_d WHERE w_d.{taker} IN (SELECT w_t.[Id] FROM [AspNetUsers] w_t WHERE "
            + $"w_t.[UserName] = {param(userName)}){held})";

        string Read(string column, string name) => RecordFields.IsUtc(model, name) ? Clock.LocalSql(column) : column;
    }

    /// <summary>The condition of <c>under</c> on the member column <paramref name="member"/>: the row <c>id</c> of the tree or one below it, over active rows
    /// only and, with <c>owner</c>, over the rows that belong to nobody or to the reader.</summary>
    public static string UnderCondition(JsonObject under, string member, string? userName, Func<object?, string> param)
    {
        if (Str(under["model"]) is not { } model || !RecordSql.IsModel(model) || LookupTargets.Column(model, Str(under["parent"])) is not { } parent
            || LookupTargets.IdColumn(model) is not { } id)
            return "1 = 0";
        if (RecordLookups.Id(AsText(under["id"])) is not { } root) return "1 = 0";
        string? owner = null, me = null;
        if (under["owner"] is not null)
        {
            if (LookupTargets.Column(model, Str(under["owner"])) is not { } ownerColumn) return "1 = 0";
            owner = ownerColumn;
            me = userName is null ? null : param(userName);
        }
        var active = LookupTargets.Column(model, "is-active");
        var table = RecordSql.Quoted(model);
        var node = param(root);
        string Seen(string alias) => (active is null ? "" : $" AND {(active.StartsWith('[') ? alias + "." : "")}{active} = 1")
            + (owner is null ? "" : $" AND ({alias}.{owner} IS "
                + $"NULL{(me is null ? "" : $" OR {alias}.{owner} IN (SELECT w_o.[Id] FROM [AspNetUsers] w_o WHERE w_o.[UserName] = {me})")})");
        // One more level each time: the node, the rows whose parent is the node, whose parent's parent is the node,...
        var level = $"SELECT w_t0.{id} FROM {table} w_t0 WHERE w_t0.{id} = {node}{Seen("w_t0")}";
        var branches = new List<string>();
        for (var i = 1; i <= Levels; i++)
        {
            branches.Add($"{member} IN ({level})");
            level = $"SELECT w_t{i}.{id} FROM {table} w_t{i} WHERE w_t{i}.{parent} IN ({level}){Seen("w_t" + i.ToString(CultureInfo.InvariantCulture))}";
        }
        return "(" + string.Join(" OR ", branches) + ")";
    }
}
