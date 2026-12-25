using System.Text.Json.Nodes;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): a part of a record where that holds only while the request asks for it. A list page with an on/off filter ("only the rows that ...") names the conditions
// of the filter once, and the read applies them when the request's parameter has the asked value:
//   "$when": [ { "param": "lowOnly", "where": { "exists": { ... } } },                      applied when the parameter is "true" (the default value asked)
//              { "param": "scope", "equals": "mine", "where": { "owner": "$userEmployee" } },
//              { "without": "Order.ViewAll", "where": { "$or": [ { "group": "$userDepartment" }, { "group": null } ] } } ]
// SCRUM-1082: beside "equals", "not": ["all", "trash"] (the parameter is none of these values; also when the request gives none) and "given": true (any value) or false (SCRUM-1398: the request gives none).
// SCRUM-1087: "without": a permission; the inner where narrows the read for a user who does not hold it (also for a read without a user). SCRUM-1385: "with": it narrows the read of a user who
// holds it. A right may stand beside a param; the entry then holds when both do.
// 1 to 30 entries; the inner where is the where grammar without "$when" and without "byParam". Entries that name the same field or part are joined ("$all"): none replaces another.
// The parameter is read as "param:" is (the grid filter f.name or the query value). Only at the top level of a where.
public static class RecordWhereWhen
{
    public const string Key = "$when";
    public const string Without = "without", With = "with";
    public const int Max = 30;
    private const string DefaultValue = "true";

    private static IEnumerable<JsonObject> Entries(JsonNode? node) => (node as JsonArray ?? []).OfType<JsonObject>();

    /// <summary>The shape of the entry inside <paramref name="outer"/>: see the head of the file.</summary>
    public static bool Shape(JsonNode? node, JsonObject outer)
    {
        if (node is not JsonArray { Count: >= 1 and <= Max } list || list.Any(e => e is not JsonObject)) return false;
        foreach (var entry in Entries(list))
        {
            if (entry.Any(p => !PEMS.Application.Definitions.CatalogInputs.Of("where.when").Contains(p.Key))) return false;
            if (new[] { Without, With }.Any(k => entry[k] is { } right && !RecordSql.Permission.IsMatch(EntityJson.Str(right) ?? ""))) return false;
            if (entry["param"] is { } param ? !RecordLookups.Label.IsMatch(EntityJson.Str(param) ?? "")
                : entry[Without] is null && entry[With] is null || entry["equals"] is not null || entry["not"] is not null || entry["given"] is not null) return false;
            if (new[] { "equals", "not", "given" }.Count(k => entry[k] is not null) > 1) return false;
            if (entry["not"] is { } not && !(not is JsonArray { Count: >= 1 and <= 20 } values && values.All(v => EntityJson.Str(v) is { Length: > 0 and <= 100 }))) return false;
            if (entry["given"] is { } given && !(given is JsonValue gv && gv.TryGetValue<bool>(out _))) return false;
            if (entry["equals"] is { } equals && !(equals is JsonValue && EntityJson.Str(equals) is { Length: > 0 and <= 100 })) return false;
            if (entry["where"] is not JsonObject inner || inner.ContainsKey(Key) || inner.Any(p => p.Value is JsonObject o && o.ContainsKey(RecordWhere.ByParam))) return false;
            if (!RecordWhere.IsWhere(inner, requireEntry: true)) return false;
        }
        return true;
    }

    /// <summary>The own fields the inner wheres read (for the start-up check of a where's names).</summary>
    public static IEnumerable<string> FieldNames(JsonNode? node) => Entries(node).SelectMany(e => RecordWhere.FieldNames(e["where"] as JsonObject));

    /// <summary>The permissions of the <c>without</c> and <c>with</c> entries that the signed-in user holds (none without a user: the read stays narrow).</summary>
    public static async Task<IReadOnlySet<string>> HeldAsync(IServiceProvider services, JsonObject? where)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asked in Entries(where?[Key]).SelectMany(e => new[] { EntityJson.Str(e[Without]), EntityJson.Str(e[With]) }).OfType<string>().Distinct(StringComparer.Ordinal))
            if (services.GetService(typeof(ICurrentUserContext)) is ICurrentUserContext { Roles.Count: > 0 } user && services.GetService(typeof(IPermissionService)) is IPermissionService permissions
                && asked.Split('.') is [var module, var action] && await permissions.HasPermissionAsync(user.Roles, module, action)) held.Add(asked);
        return held;
    }

    /// <summary>Whether the entry holds for the value the request gives: any (<c>given</c>), none of <c>not</c>, or the one of <c>equals</c> ("true" when left out).</summary>
    private static bool Asked(JsonObject entry, string? asked)
        => entry["given"] is JsonValue given ? given.GetValue<bool>() != string.IsNullOrEmpty(asked)
            : entry["not"] is JsonArray not ? !not.Any(v => string.Equals(asked, EntityJson.Str(v), StringComparison.OrdinalIgnoreCase))
            : string.Equals(asked, EntityJson.Str(entry["equals"]) ?? DefaultValue, StringComparison.OrdinalIgnoreCase);

    /// <summary>The where with the entry replaced by the inner wheres the request asks for, and those for a user without a permission (<paramref name="held"/>: the ones held); the where itself when it has no such entry.</summary>
    public static JsonObject? Apply(JsonObject? where, Func<string, string?>? parameter, IReadOnlySet<string>? held = null)
    {
        if (where is null || !where.ContainsKey(Key)) return where;
        var applied = new JsonObject();
        var joined = new List<JsonNode?>();   // SCRUM-1082: a group whose names the where holds already stands beside it
        foreach (var (name, value) in where) if (name != Key) applied[name] = value?.DeepClone();
        foreach (var entry in Entries(where[Key]))
        {
            if (EntityJson.Str(entry[Without]) is { } without && held?.Contains(without) == true || EntityJson.Str(entry[With]) is { } needed && held?.Contains(needed) != true) continue;
            if (entry["param"] is not null && !Asked(entry, parameter?.Invoke(EntityJson.Str(entry["param"]) ?? "")?.Trim())) continue;
            if (entry["where"] is not JsonObject inner) continue;
            if (inner.Any(p => applied.ContainsKey(p.Key)))
            {
                // bound here: an optional parameter without a value drops its own condition only, never the whole list of groups; a missing required one stays, and the read then keeps no row
                var bound = EntityFilters.BindParams(inner, parameter ?? (_ => null)) ?? inner;
                if (bound.Count > 0) joined.Add(bound.DeepClone());
            }
            else foreach (var (name, value) in inner) applied[name] = value?.DeepClone();
        }
        if (joined.Count > 0)
        {
            foreach (var group in RecordWhereGroups.Groups(applied[RecordWhereGroups.AllKey])) joined.Add(group.DeepClone());
            applied[RecordWhereGroups.AllKey] = new JsonArray(joined.ToArray());
        }
        return applied;
    }
}
