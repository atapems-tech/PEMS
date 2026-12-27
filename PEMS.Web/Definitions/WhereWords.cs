using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

/// <summary>
/// The words of a fixed <c>where</c> every record source shares: an operator object (<c>"status": { "notIn": ["closed", "completed"] }</c>), <c>"$now"</c>, an OR group (<see cref="OrKey"/>) and a value
/// the request gives (<c>"document": "param:documentId"</c>), bound on the server by <see cref="BindParams"/> before anything is read.
/// </summary>
public static class WhereWords
{
    /// <summary>The operator of an empty field: <c>{ "null": true }</c>, or <c>false</c> for one with a value.</summary>
    public const string IsNull = "null";

    /// <summary>A list of conditions of which one must hold: <c>"$or": [ { … }, { … } ]</c>.</summary>
    public const string OrKey = "$or";

    /// <summary>The prefix of a value the request gives (<c>"param:documentId"</c>); a missing one reads no row, unless it ends with <see cref="OptionalParamSuffix"/>: then only its condition is dropped.</summary>
    public const string ParamPrefix = "param:";

    public const string OptionalParamSuffix = "?";

    /// <summary>One operator of a field as grid filters: <c>notIn</c> is one <c>ne</c> per value, <c>"$now"</c> the time of the read, on a column kept in UTC the UTC time.</summary>
    public static IEnumerable<GridFilter> Filters(string name, string op, JsonNode? value, bool utc = false) => op switch
    {
        "in" => [new(name, "in", string.Join(',', Values(value)))],
        "notIn" => Values(value).Select(v => new GridFilter(name, "ne", v)),
        _ => [new(name, op, Text(value) is var text && text == "$now" ? (utc ? DateTime.SpecifyKind(Clock.UtcNow, DateTimeKind.Unspecified) : Clock.Now).ToString("o", CultureInfo.InvariantCulture) : text)],
    };

    /// <summary>SCRUM-1191: true for a parameter value <c>"param:&lt;name&gt;"</c>; SCRUM-1105: or an optional one, <c>"param:&lt;name&gt;?"</c>.</summary>
    public static bool IsParamValue(JsonNode? node) => ParamOf(node) is not null;

    /// <summary>SCRUM-1105 (B5): the name of a parameter value and whether it is optional (<c>"param:projectId?"</c>); null for any other value or a parameter without a name.</summary>
    public static (string Name, bool Optional)? ParamOf(JsonNode? node)
    {
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.String || (string)v! is not { } s || !s.StartsWith(ParamPrefix, StringComparison.Ordinal)) return null;
        var name = s[ParamPrefix.Length..];
        var optional = name.EndsWith(OptionalParamSuffix, StringComparison.Ordinal);
        if (optional) name = name[..^OptionalParamSuffix.Length];
        return name.Length > 0 ? (name, optional) : null;
    }

    /// <summary>SCRUM-1191: true when a parameter value appears anywhere in <paramref name="node"/> (a where, an operator object, a list).</summary>
    public static bool HasParam(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(e => HasParam(e.Value)),
        JsonArray a => a.Any(HasParam),
        _ => IsParamValue(node),
    };

    private static readonly HashSet<string> Narrowing = ["eq", "in", RecordWhere.LinkedFrom, RecordWhere.LinkedTo, RecordTreeWhere.Key];

    /// <summary>
    /// SCRUM-1417: true when the where keeps no row without a value the request must give (<c>"param:id"</c>; the optional <c>"param:id?"</c> is dropped when it is missing) or a value of the signed-in
    /// user: a field equal to it, an existence under it, or each branch of an OR group. A comparison (<c>ne</c>, <c>gte</c>) binds nothing: a request can make it hold for every row.
    /// </summary>
    public static bool IsBound(JsonNode? where) => where is JsonObject entries && entries.Any(e => e.Key.Split('.')[^1] switch
    {
        OrKey => e.Value is JsonArray { Count: > 0 } ways && ways.All(IsBound),
        RecordWhereGroups.AllKey => e.Value is JsonArray groups && groups.Any(IsBound),
        RecordWhere.Exists => IsBound((e.Value as JsonObject)?["where"]),
        RecordWhere.NotExists => false,
        var name when name.StartsWith('$') => false,
        _ => e.Value is JsonObject operators ? operators.Any(o => Narrowing.Contains(o.Key) && Gives(o.Value)) : Gives(e.Value),
    });

    private static bool Gives(JsonNode? value) => value switch
    {
        JsonObject o => o.Any(e => Gives(e.Value)),
        JsonArray a => a.Any(Gives),
        _ => ParamOf(value) is { } param ? !param.Optional : Str(value)?.StartsWith(RecordRowAccess.User, StringComparison.Ordinal) == true,
    };

    /// <summary>
    /// SCRUM-1191 (E1): <paramref name="where"/> with every parameter value replaced by the request's value (<paramref name="value"/> gives it by name). A plain value of an entry becomes
    /// <c>{ "eq": value }</c>, so it goes through this grammar and the text conversion of the grid filters; a value inside an operator or a list is replaced where it stands.
    /// The same object when it names no parameter; null when a parameter it names is missing or blank, and the caller then reads no row (fail closed).
    /// SCRUM-1105 (B5): a missing or blank OPTIONAL parameter (<c>"param:projectId?"</c>) drops only the smallest condition that holds it: the entry of a plain value, the operator it is the
    /// value of, or the whole list of an <c>in</c> / <c>notIn</c>; an operator object left empty drops in turn. The rest of the where stays.
    /// </summary>
    public static JsonObject? BindParams(JsonObject? where, Func<string, string?> value)
    {
        if (where is null || !HasParam(where)) return where;
        var missing = false;
        // Drop: the node held a missing optional parameter, so the condition it belongs to is left out
        (JsonNode? Node, bool Drop) Bind(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    var copy = new JsonObject();
                    foreach (var (k, v) in o)
                    {
                        // SCRUM-1250 (ERP round 1): a missing optional parameter of a day operator is today, not a dropped condition (WhereDays)
                        if (WhereDays.Is(k) && ParamOf(v) is { } dayParam && dayParam.Optional && string.IsNullOrWhiteSpace(value(dayParam.Name))) { copy[k] = WhereDays.Today; continue; }
                        var b = Bind(v);
                        if (!b.Drop) copy[k] = b.Node;
                    }
                    return o.Count > 0 && copy.Count == 0 ? (null, true) : (copy, false);
                case JsonArray a:
                    var items = a.Select(Bind).ToList();
                    return items.Any(i => i.Drop) ? (null, true) : (new JsonArray(items.Select(i => i.Node).ToArray()), false);
                default:
                    if (ParamOf(node) is not { } param) return (node?.DeepClone(), false);
                    var text = value(param.Name);
                    if (!string.IsNullOrWhiteSpace(text)) return (JsonValue.Create(text.Trim()), false);
                    if (param.Optional) return (null, true);
                    missing = true;
                    return (null, false);
            }
        }
        var bound = new JsonObject();
        foreach (var (name, node) in where)
        {
            var b = Bind(node);
            if (b.Drop) continue;
            bound[name] = IsParamValue(node) ? new JsonObject { ["eq"] = b.Node } : b.Node;
        }
        return missing ? null : bound;
    }

    private static IEnumerable<string> Values(JsonNode? node) => node is JsonArray a ? a.Select(Text) : [];

    private static string Text(JsonNode? node) => node switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => (string)v!,
        _ => node.ToJsonString(),
    };
}
