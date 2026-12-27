using System.Data;
using System.Data.Common;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>A WHERE clause built from definition data and the grid request: names are checked against the record type, values are parameters.</summary>
public sealed class RecordFilter(RecordType type, List<object?> parameters)
{
    private readonly List<string> _conditions = [];

    public string Param(object? value) => RecordDb.Param(parameters, value);

    public string Sql => _conditions.Count == 0 ? "" : " WHERE " + string.Join(" AND ", _conditions);

    public void Add(string condition) => _conditions.Add(condition);

    /// <summary>Keeps the rows whose field holds the value; without a value the rows where it is empty.</summary>
    public void Equal(string name, object? value) => Add(RecordSql.Column(type, name) + (value is null ? " IS NULL" : " = " + Param(value)));

    /// <summary>Keeps the rows that hold the posted values <paramref name="match"/> names (field to value name); false when a field is unknown or a value does not fit it.</summary>
    public bool Match(JsonObject? match, IReadOnlyDictionary<string, string?> values, string? userName)
    {
        foreach (var (name, valueName) in match ?? [])
        {
            if (RecordFields.Of(type, name) is not { } field) return false;
            var value = RecordValues.ConvertHeld(field, values.GetValueOrDefault(Str(valueName) ?? ""), userName);
            if (value is EntityJson.NotConvertible) return false;
            Equal(name, value);
        }
        return true;
    }

    /// <summary>SCRUM-1384: the column holds one of the values, any number of them: a list longer than the parameters of a statement is one parameter, read by the database.</summary>
    public void Among(string column, IReadOnlyCollection<object?> values)
    {
        string AsOne() => $"SELECT [value] FROM OPENJSON({Param(new JsonArray(values.Select(v => (JsonNode?)RowsPipelineStages.Text(v)).ToArray()).ToJsonString())})";
        Add($"{column} IN ({(values.Count <= MaxListed ? string.Join(", ", values.Select(Param)) : AsOne())})");
    }

    /// <summary>SCRUM-1250 (P8): the target model of each lookup a path of the where goes through (<see cref="RecordWhere.PrepareAsync"/>); null for a where without paths.</summary>
    public IReadOnlyDictionary<string, RecordType>? Targets { get; set; }

    /// <summary>Keeps the rows the <paramref name="where"/> of a definition keeps; <paramref name="parameter"/> gives the value of a parameter it names.</summary>
    public async Task WhereAsync(IServiceProvider services, JsonObject? where, Func<string, string?>? parameter, string? userName, CancellationToken ct)
        => Fixed(await RecordWhere.PrepareAsync(services, this, type, where, parameter, ct), userName);

    /// <summary>SCRUM-1250 (P8): a filter of its own conditions over the same parameters: a group of <c>$or</c>, or (<paramref name="other"/>) the rows of the model a path points to.</summary>
    internal RecordFilter Branch(RecordType? other = null) => new(other ?? type, parameters) { Targets = other is null ? Targets : null, RowsIn = RowsIn };

    /// <summary>SCRUM-1087: the rows of other models the entries <c>inRows</c> of the where name (<see cref="RecordRowsIn"/>), looked up when the where was prepared.</summary>
    internal List<RecordRowsIn.Rows> RowsIn { get; init; } = [];

    /// <summary>
    /// The fixed filters of a definition (<c>where</c>): name to value; <c>"$user"</c> is the signed-in user name. SCRUM-1027: a text on a lookup field to a record type or a model is the row key
    /// (RecordKey) of the target row, as in reference data (<c>"group": "STAFF"</c>); no such row matches nothing.
    /// </summary>
    public void Fixed(JsonObject? where, string? userName)
    {
        if (where is null) return;
        foreach (var (name, given) in where)
        {
            // SCRUM-1250 (P8, P4): $or, exists, notExists, a path, a user word, linked ids
            if (RecordWhere.Special(this, type, name, given, userName)) continue;
            var v = RecordWhere.Dated(given);   // SCRUM-1250 (P8): "$today"
            var field = RecordFields.Of(type, name) ?? throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
            if (v is null) { Add(RecordSql.Column(type, name) + " IS NULL"); continue; }
            if (v is JsonObject operators) { Operators(name, operators); continue; }   // SCRUM-1250 (E13)
            if (field.Type == "lookup" && field.Target is { } target && RecordSql.IsTypeKey(target) && Str(v) is { } rowKey
                && RecordLookups.Id(rowKey) is null && rowKey != "$user")
            {
                // SCRUM-1425: a model has the same two columns under its own names
                var (id, key) = RecordSql.IsModel(target) ? ("id", "record-key") : ("Id", "RecordKey");
                Add($"{RecordSql.Column(type, name)} = (SELECT TOP (1) [{id}] FROM {RecordSql.Quoted(target)} WHERE [{key}] = {Param(rowKey)})");
                continue;
            }
            var value = RecordValues.Convert(field, AsText(v)!, userName);
            if (value is EntityJson.NotConvertible) throw new GridQueryException($"The value of '{name}' does not fit its type.");
            Equal(name, value);
        }
    }

    /// <summary>
    /// SCRUM-1250 (E13): the shape of a fixed <c>where</c>: an object of field names, each a plain value (or null) or the operator form (<see cref="WhereOperators"/>; <c>in</c> and <c>notIn</c> a
    /// list of 1 to 50 plain values, <c>null</c> true or false, the others one plain value). <paramref name="requireEntry"/>: at least one entry. The names are checked against the record type when it runs.
    /// </summary>
    // SCRUM-1250 (P8): one grammar, with the parts of RecordWhere
    public static bool IsWhere(JsonNode? node, bool requireEntry = false) => RecordWhere.IsWhere(node, requireEntry);

    /// <summary>SCRUM-1250 (P8): the words of the where grammar, for a definition error.</summary>
    public const string WhereShape = "where is an object: a field to a value or to operators (eq, ne, gt, gte, lt, lte, in, notIn, null), a path lookup.field, \"$or\" (2 to 10 groups), exists / notExists ({ model | entity, match, user | userId | employee, where }), and on a link list linkedFrom / linkedTo ({ model, field, id }).";

    /// <summary>The check of the <c>where</c> of a source.</summary>
    internal static void CheckWhere(JsonObject? parameters, List<DefinitionFieldError> errors)
        => errors.Expect(parameters?["where"], w => w is JsonObject && IsWhere(w), "/where", parameters?["where"] is JsonObject ? WhereShape : "where is an object: field to value.");

    /// <summary>SCRUM-1250 (E13): the operators the object form of a fixed <c>where</c> entry may name (the grammar of <see cref="WhereWords"/>, without paths, lookups and user values).</summary>
    // SCRUM-1250 (ERP round 1): codeEq, codeHas (RecordCodeKey)
    public static readonly IReadOnlySet<string> WhereOperators = new HashSet<string>(StringComparer.Ordinal) { "eq", "ne", "gt", "gte", "lt", "lte", "in", "notIn", "contains", WhereWords.IsNull, RecordCodeKey.Equal, RecordCodeKey.Has };

    /// <summary>The most values of one <c>in</c> list (a statement takes about two thousand parameters).</summary>
    public const int MaxListed = 1000;

    /// <summary>SCRUM-1250 (E13): the conditions so far, ANDed, without <c>WHERE</c> (<c>1 = 1</c> for none): a measure's own where inside a <c>CASE</c>.</summary>
    public string Condition => _conditions.Count == 0 ? "1 = 1" : string.Join(" AND ", _conditions);

    /// <summary>
    /// SCRUM-1250 (E13 of the MOC pilot): the object form of a fixed <c>where</c> entry, in the shared words of a where (<see cref="WhereWords.Filters"/>):
    /// <c>"status": { "notIn": ["closed", "rejected"] }</c>, <c>{ "ne": "low" }</c>, <c>{ "in": [...] }</c>, <c>gt</c>, <c>gte</c>, <c>lt</c>, <c>lte</c> (<c>"$now"</c> is the time of the read) and
    /// <c>{ "null": true }</c>. Each operator becomes the grid filter of the same name on the field (<see cref="Column"/>); <c>notIn</c> is one <c>ne</c> per value.
    /// </summary>
    private void Operators(string name, JsonObject operators)
    {
        foreach (var (op, value) in operators)
        {
            if (!WhereOperators.Contains(op)) throw new GridQueryException($"'{op}' is not an operator of a where.");
            if (op == WhereWords.IsNull)
            {
                Add(RecordSql.Column(type, name) + (IsYesNo(value) && !On(value) ? " IS NOT NULL" : " IS NULL"));
                continue;
            }
            // SCRUM-1250 (ERP round 1): a typed code against the code of a text field, separators and case left out
            if (op is RecordCodeKey.Equal or RecordCodeKey.Has)
            {
                if (RecordFields.Of(type, name) is not { IsText: true }) throw new GridQueryException($"'{op}' compares a text field.");
                Add(RecordCodeKey.Condition(op, RecordSql.Column(type, name), value, Param));
                continue;
            }
            foreach (var filter in WhereWords.Filters(name, op, value, RecordFields.IsUtc(type, name)))
                Column(filter, [name]);
        }
    }

    /// <summary>One column filter of the grid (the operators of <see cref="GridFilter"/>) on an exposed name.</summary>
    public void Column(GridFilter f, IReadOnlyCollection<string> exposed)
    {
        var name = exposed.FirstOrDefault(n => string.Equals(n, f.Field, StringComparison.OrdinalIgnoreCase)) ?? throw new GridQueryException($"'{f.Field}' cannot be filtered.");
        var field = RecordFields.Of(type, name)!;
        var column = RecordSql.Column(type, name);
        object? Value(string text)
        {
            var v = RecordValues.Convert(field, text, null);
            return v is EntityJson.NotConvertible ? throw new GridQueryException($"'{text}' is not a value of '{name}'.") : v;
        }
        var op = f.Op is "" ? (field.IsText ? "contains" : "eq") : f.Op;
        switch (op)
        {
            case "eq": Add(field.IsText ? $"LOWER({column}) = LOWER({Param(f.Value.Trim())})" : $"{column} = {Param(Value(f.Value))}"); break;
            case "ne": Add(field.IsText ? $"({column} IS NULL OR LOWER({column}) <> LOWER({Param(f.Value.Trim())}))" : $"({column} IS NULL OR {column} <> {Param(Value(f.Value))})"); break;
            case "contains" or "startsWith" or "endsWith":
                if (!field.IsText) throw new GridQueryException($"'{name}' is not text.");
                Add($"{column} LIKE {Param(RecordSql.Like(f.Value.Trim(), op != "startsWith", op != "endsWith"))} ESCAPE '\\'"); break;
            case "gt": Add($"{column} > {Param(Value(f.Value))}"); break;
            case "gte": Add($"{column} >= {Param(Value(f.Value))}"); break;
            case "lt": Add($"{column} < {Param(Value(f.Value))}"); break;
            case "lte": Add($"{column} <= {Param(Value(f.Value))}"); break;
            case "in":
                var items = f.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (items.Length == 0) throw new GridQueryException("in takes at least one value.");
                Among(column, items.Select(i => field.IsText ? i : Value(i)).ToList()); break;
            case "range":
                var parts = f.Value.Split("..");
                if (parts.Length != 2) throw new GridQueryException("range is from..to.");
                if (parts[0].Length > 0) Add($"{column} >= {Param(Value(parts[0]))}");
                if (parts[1].Length > 0) Add($"{column} < {Param(Value(parts[1]))}");
                break;
            case "empty": Add(field.IsText ? $"({column} IS NULL OR {column} = N'')" : $"{column} IS NULL"); break;
            default: throw new GridQueryException($"'{f.Op}' is not a filter operator.");
        }
    }

    /// <summary>The quick search: any of the searched text names contains the text.</summary>
    public void Search(string? q, IReadOnlyList<string> searched, IReadOnlyList<string>? expressions = null, bool words = false)
    {
        if (string.IsNullOrWhiteSpace(q) || searched.Count + (expressions?.Count ?? 0) == 0) return;
        if (words)   // SCRUM-1250 (ERP round 1): every word in one of the columns, separators ignored (RecordSearchWords)
        {
            var columns = searched.Select(s => RecordSql.Column(type, s)).Concat(expressions ?? []).Select(RecordSearchWords.Bare).ToList();
            foreach (var word in RecordSearchWords.Split(q))
            {
                var like = Param(RecordSql.Like(word, true, true));
                Add("(" + string.Join(" OR ", columns.Select(c => $"{c} LIKE {like} ESCAPE '\\'")) + ")");
            }
            return;
        }
        var p = Param(RecordSql.Like(q.Trim(), true, true));
        // SCRUM-1250 (G5): expressions = a property of a looked-up row
        Add("(" + string.Join(" OR ", searched.Select(s => RecordSql.Column(type, s)).Concat(expressions ?? []).Select(c => $"{c} LIKE {p} ESCAPE '\\'")) + ")");
    }
}
