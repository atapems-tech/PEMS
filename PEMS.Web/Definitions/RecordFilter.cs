using System.Data;
using System.Data.Common;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>A WHERE clause built from definition data and the grid request: names are checked against the model, values are parameters.</summary>
public sealed class RecordFilter(RecordModel type, Func<object?, string> param)
{
    private readonly List<string> _conditions = [];

    public RecordFilter(RecordModel type, List<object?> parameters) : this(type, v => RecordDb.Param(parameters, v)) { }

    /// <summary>The filter of an access rule or a gate: what cannot be read keeps no row (a list refuses it), and the models of its paths and memberships are
    /// those <paramref name="type"/> is bound to.</summary>
    internal bool Access { get; init; }

    public string Param(object? value) => param(value);

    public string Sql => _conditions.Count == 0 ? "" : " WHERE " + string.Join(" AND ", _conditions);

    public void Add(string condition) => _conditions.Add(condition);

    /// <summary>Keeps the rows whose field holds the value; without a value the rows where it is empty.</summary>
    public void Equal(string name, object? value) => Add(RecordSql.Column(type, name) + (value is null ? " IS NULL" : " = " + Param(value)));

    /// <summary>Keeps the rows that hold the posted values <paramref name="match"/> names (field to value name); false when a field is unknown or a value does
    /// not fit it.</summary>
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

    /// <summary>The column holds one of the values, any number of them: a list longer than the parameters of a statement is one parameter, read by the
    /// database.</summary>
    public void Among(string column, IReadOnlyCollection<object?> values) => Add($"{column} IN ({Params(values)})");

    private string Params(IReadOnlyCollection<object?> values) => values.Count <= MaxListed ? string.Join(", ", values.Select(Param))
        : $"SELECT [value] FROM OPENJSON({Param(new JsonArray(values.Select(v => (JsonNode?)RowsPipelineStages.Text(v)).ToArray()).ToJsonString())})";

    /// <summary>The target model of each lookup a path of the where goes through (<see cref="RecordWhere.PrepareAsync"/>); null for a where without
    /// paths.</summary>
    public IReadOnlyDictionary<string, RecordModel>? Targets { get; set; }

    /// <summary>The model a path goes on to through <paramref name="lookup"/>; null when it is no lookup to a model this filter may read.</summary>
    internal RecordModel? Target(string lookup)
        => Access ? RecordRowAccess.BoundTarget(type, lookup) : type.Field(lookup) is { Type: "lookup" } ? Targets?.GetValueOrDefault(lookup) : null;

    /// <summary>Keeps the rows the <paramref name="where"/> of a definition keeps; <paramref name="parameter"/> gives the value of a parameter it
    /// names.</summary>
    public async Task WhereAsync(IServiceProvider services, JsonObject? where, Func<string, string?>? parameter, string? userName, CancellationToken ct)
        => Fixed(await RecordWhere.PrepareAsync(services, this, type, where, parameter, ct), userName);

    /// <summary>A filter of its own conditions over the same parameters: a group of <c>$or</c>, or (<paramref name="other"/>) the rows of the model a path
    /// points to.</summary>
    internal RecordFilter Branch(RecordModel? other = null) => new(other ?? type, param) { Access = Access, Targets = other is null ? Targets : null,
        RowsIn = RowsIn };

    /// <summary>The rows of other models the entries <c>inRows</c> of the where name (<see cref="RecordRowsIn"/>), looked up when the where was
    /// prepared.</summary>
    internal List<RecordRowsIn.Rows> RowsIn { get; init; } = [];

    /// <summary>The fixed filters of a definition (<c>where</c>): name to value; <c>"$user"</c> is the signed-in user name.</summary>
    public void Fixed(JsonObject? where, string? userName)
    {
        foreach (var (name, given) in where ?? [])
            try { Entry(name, given, userName); }
            catch (Exception unread) when (Access && unread is (GridQueryException or ExpressionException)) { Add("1 = 0"); }
    }

    private void Entry(string name, JsonNode? given, string? userName)
    {
        // $or, exists, notExists, a path, a user word, linked ids
        if (RecordWhere.Special(this, type, name, given, userName)) return;
        var v = RecordWhere.Dated(given);   // "$today"
        var field = RecordFields.Of(type, name) ?? throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
        if (v is null) Equal(name, null);
        else if (v is JsonObject operators) Operators(name, field, operators, userName);
        else if (field.Type == "lookup" && field.Target is { } target && RecordSql.IsModel(target) && Str(v) is { } rowKey
            && RecordLookups.Id(rowKey) is null && rowKey != RecordRowAccess.User)
            Add($"{RecordSql.Column(type, name)} = (SELECT TOP (1) [id] FROM {RecordSql.Quoted(target)} WHERE [record-key] = {Param(rowKey)})");
        else Equal(name, Converted(name, field, AsText(v), userName));
    }

    // an access rule that names nothing ("$user" of nobody) is no question for the empty rows
    private object? Converted(string name, RecordField field, string? text, string? userName)
    {
        var value = RecordValues.Convert(field, text, userName);
        return value is EntityJson.NotConvertible || Access && value is null ? throw new GridQueryException($"The value of '{name}' does not fit its type.")
            : RecordFields.Stored(type, name, value);
    }

    /// <summary><c>in</c> and <c>notIn</c> (which keeps an empty field). The value of a request may hold several, parted by commas; an access rule means each
    /// value as it is written.</summary>
    private void Listed(string name, RecordField field, bool isIn, JsonArray? given, string? userName)
    {
        var texts = (given ?? []).Select(v => Str(v) is RecordRowAccess.User ? userName : AsText(v));
        if (isIn && !Access) texts = texts.SelectMany(t => (t ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var values = texts.Select(t => field.IsText && !Access ? t ?? "" : Converted(name, field, t, userName)).ToList();
        if (values.Count == 0) throw new GridQueryException($"The list of '{name}' takes at least one value.");
        var column = RecordSql.Column(type, name);
        if (isIn) Among(column, values);
        else Add($"({column} IS NULL OR {column} NOT IN ({Params(values)}))");
    }

    /// <summary>The shape of a fixed <c>where</c>: an object of field names, each a plain value (or null) or the operator form (<see cref="WhereOperators"/>;
    /// <c>in</c> and <c>notIn</c> a list of 1 to 50 plain values, <c>null</c> true or false, the others one plain value).</summary>
    // one grammar, with the parts of RecordWhere
    public static bool IsWhere(JsonNode? node, bool requireEntry = false) => RecordWhere.IsWhere(node, requireEntry);

    /// <summary>The words of the where grammar, for a definition error.</summary>
    public const string WhereShape = "where is an object: a field to a value or to operators (eq, ne, gt, gte, lt, lte, in, notIn, null), a path lookup.field, "
        + "\"$or\" (2 to 10 groups), exists / notExists ({ model | entity, match, user | userId | employee, where }), and on a link list linkedFrom / linkedTo "
        + "({ model, field, id }).";

    internal static void CheckWhere(JsonObject? parameters, List<DefinitionFieldError> errors)
        => errors.Expect(parameters?["where"], w => w is JsonObject && IsWhere(w), "/where", parameters?["where"] is JsonObject ? WhereShape
            : "where is an object: field to value.");

    /// <summary>The operators the object form of a fixed <c>where</c> entry may name (the grammar of <see cref="WhereWords"/>, without paths, lookups and user
    /// values).</summary>
    // codeEq, codeHas (RecordCodeKey)
    public static readonly IReadOnlySet<string> WhereOperators = new HashSet<string>(StringComparer.Ordinal) { "eq", "ne", "gt", "gte", "lt", "lte", "in",
        "notIn", "contains", WhereWords.IsNull, RecordCodeKey.Equal, RecordCodeKey.Has };

    /// <summary>The most values of one <c>in</c> list (a statement takes about two thousand parameters).</summary>
    public const int MaxListed = 1000;

    /// <summary>The conditions so far, ANDed, without <c>WHERE</c> (<c>1 = 1</c> for none): a measure's own where inside a <c>CASE</c>.</summary>
    public string Condition => _conditions.Count == 0 ? "1 = 1" : string.Join(" AND ", _conditions);

    private void Operators(string name, RecordField field, JsonObject operators, string? userName)
    {
        foreach (var (op, value) in operators)
        {
            if (!WhereOperators.Contains(op)) throw new GridQueryException($"'{op}' is not an operator of a where.");
            if (op == WhereWords.IsNull)
            {
                Add(RecordSql.Column(type, name) + (IsYesNo(value) && !On(value) ? " IS NOT NULL" : " IS NULL"));
                continue;
            }
            // a typed code against the code of a text field, separators and case left out
            if (op is RecordCodeKey.Equal or RecordCodeKey.Has)
            {
                if (!field.IsText) throw new GridQueryException($"'{op}' compares a text field.");
                Add(RecordCodeKey.Condition(op, RecordSql.Column(type, name), value, Param));
                continue;
            }
            if (op is "in" or "notIn") Listed(name, field, op == "in", value as JsonArray, userName);
            else Column(WhereWords.Filter(name, op, value), [name]);
        }
    }

    public void Column(GridFilter f, IReadOnlyCollection<string> exposed)
    {
        var name = exposed.FirstOrDefault(n => string.Equals(n, f.Field, StringComparison.OrdinalIgnoreCase))
            ?? throw new GridQueryException($"'{f.Field}' cannot be filtered.");
        var field = RecordFields.Of(type, name)!;
        var column = RecordSql.Column(type, name);
        object? Value(string text)
        {
            var v = RecordValues.Convert(field, text, null);
            return v is EntityJson.NotConvertible ? throw new GridQueryException($"'{text}' is not a value of '{name}'.") : RecordFields.Stored(type, name, v);
        }
        if (f.Op is "") f = f with { Op = field.IsText ? "contains" : "eq" };
        if (field.ClrType == typeof(DateTime?)) f = WhereDays.Whole(f);
        switch (f.Op)
        {
            case "eq": Add(field.IsText ? $"LOWER({column}) = LOWER({Param(f.Value.Trim())})" : $"{column} = {Param(Value(f.Value))}"); break;
            case "ne": Add(field.IsText ? $"({column} IS NULL OR LOWER({column}) <> LOWER({Param(f.Value.Trim())}))"
                : $"({column} IS NULL OR {column} <> {Param(Value(f.Value))})"); break;
            case "contains" or "startsWith" or "endsWith":
                if (!field.IsText) throw new GridQueryException($"'{name}' is not text.");
                Add($"{column} LIKE {Param(RecordSql.Like(f.Value.Trim(), f.Op != "startsWith", f.Op != "endsWith"))} ESCAPE '\\'"); break;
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
        if (words)   // every word in one of the columns, separators ignored (RecordSearchWords)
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
        // expressions = a property of a looked-up row
        Add("(" + string.Join(" OR ", searched.Select(s => RecordSql.Column(type, s)).Concat(expressions ?? []).Select(c => $"{c} LIKE {p} ESCAPE '\\'"))
            + ")");
    }
}
