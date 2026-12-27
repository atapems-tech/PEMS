using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The SQL of the words that every where shares: the where of a list (<see cref="RecordWhere"/>), of a row access rule or a gate
/// (<see cref="RecordRowAccess"/>) and of a row set (<see cref="RecordSets"/>). Every value is a parameter. A part that is not set up reads "1 = 0": it never
/// widens the read.
/// </summary>
public static class WhereSql
{
    private const string Never = "1 = 0", ByUser = "user", ByUserId = "userId", ByEmployee = "employee";
    private static readonly Dictionary<string, string> Compare = new(StringComparer.Ordinal) { ["gt"] = ">", ["gte"] = ">=", ["lt"] = "<", ["lte"] = "<=" };

    /// <summary>A value of a column: a plain value, or operators.</summary>
    public static bool IsValue(JsonNode? value) => value is null or JsonValue || value is JsonObject { Count: > 0 } operators && operators.All(p => p.Key switch
    {
        "eq" or "ne" => p.Value is null or JsonValue,
        "gt" or "gte" or "lt" or "lte" => p.Value is JsonValue,
        "in" or "notIn" => p.Value is JsonArray { Count: > 0 } list && list.All(v => v is JsonValue),
        WhereWords.IsNull => p.Value is JsonValue on && on.TryGetValue<bool>(out _),
        _ => false,
    });

    /// <summary>The condition of the operators on <paramref name="column"/>; <c>ne</c> and <c>notIn</c> keep an empty value, as the same operators of a where
    /// do.</summary>
    public static string Operators(string column, JsonObject operators, Func<object?, string> param)
    {
        object? Plain(JsonNode? node) => node is not JsonValue v ? null : v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<decimal>(out var d) ? d
            : Str(v) switch { "$now" => Clock.Now, var text => RecordWhere.DayOf(text) ?? (object?)text };
        string List(JsonNode? node) => string.Join(", ", ((JsonArray)node!).Select(v => param(Plain(v))));
        return string.Join(" AND ", operators.Select(p => p.Key switch
        {
            "eq" => p.Value is null ? $"{column} IS NULL" : $"{column} = {param(Plain(p.Value))}",
            "ne" => p.Value is null ? $"{column} IS NOT NULL" : $"({column} IS NULL OR {column} <> {param(Plain(p.Value))})",
            "in" => $"{column} IN ({List(p.Value)})",
            "notIn" => $"({column} IS NULL OR {column} NOT IN ({List(p.Value)}))",
            WhereWords.IsNull => p.Value!.GetValue<bool>() ? $"{column} IS NULL" : $"{column} IS NOT NULL",
            _ => $"{column} {Compare[p.Key]} {param(Plain(p.Value))}",
        }));
    }

    /// <summary>The condition of a plain value (null: the column is empty) or of the operators on <paramref name="column"/>.</summary>
    public static string Value(string column, JsonNode? value, Func<object?, string> param)
        => value is JsonObject operators ? Operators(column, operators, param) : ModelFlowRouting.Plain(value) is { } plain ? $"{column} = {param(plain)}"
            : $"{column} IS NULL";

    /// <summary>One of the words that stand for the reader: $userEmployee, $userId, $userDepartment, $userDisciplines.</summary>
    public static bool IsUserWord(string word)
        => word is RecordRowAccess.UserEmployee or RecordRowAccess.UserId or RecordRowAccess.UserDepartment or RecordRowAccess.UserDisciplines;

    /// <summary>The column holds what the word says of the reader; nothing without a reader, and nothing of the employee for a reader without one.</summary>
    public static string UserWord(string column, string word, string? userName, Func<object?, string> param)
    {
        if (userName is null) return Never;
        string OfEmployee(string own) => $"{column} IN (SELECT e.{own} FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE "
            + $"u.[UserName] = {param(userName)})";
        string OfUser(string own) => $"{column} IN (SELECT u.{own} FROM [AspNetUsers] u WHERE u.[UserName] = {param(userName)} AND u.{own} IS NOT NULL)";
        return word switch
        {
            RecordRowAccess.UserDepartment => OfEmployee("[DepartmentId]"),
            RecordRowAccess.UserDisciplines => OfEmployee("[DisciplineId]"),
            RecordRowAccess.UserId => OfUser("[Id]"),
            RecordRowAccess.UserEmployee => OfUser("[EmployeeId]"),
            _ => Never,
        };
    }

    /// <summary>
    /// The membership of an <c>exists</c> on rows of <paramref name="type"/> read from its own table (no alias): a row of the member model or entity matches
    /// the row, holds the <c>where</c> values and, when a user column is named, names the reader. "1 = 0" when it is not set up or names a user column while
    /// there is no reader; under <c>notExists</c> it then keeps every row the rest of the where keeps, as "no such member row" says. Without <c>match</c> it
    /// does not depend on the row and needs a where.
    /// </summary>
    /// <param name="entity">The table of a member entity; the mapped one when left out.</param>
    /// <param name="own">The SQL of a field on the side of this record (a posted value of a create gate), null for a value it does not have; the column of the
    /// row when left out.</param>
    public static string Membership(RecordType type, JsonObject? exists, string? userName, Func<object?, string> param,
        Func<string, AdoptedTable?>? entity = null, Func<string, string?>? own = null)
    {
        if (exists is null || (exists["match"] is JsonObject given ? given.Count == 0 : exists["where"] is not JsonObject { Count: > 0 })) return Never;
        if (MemberTable(exists, entity ?? RecordWhere.EntityTable) is not { } member) return Never;
        // a stored column that is an expression (an adopted status stored under another name) is read as it is, not as a column of the member table
        string? Column(string? name) => member.Column(name) is not { } column ? null : column.StartsWith('(') ? column : "w_m." + column;
        var conditions = new List<string?>();
        foreach (var (name, ownName) in exists["match"] as JsonObject ?? [])
            conditions.Add(Column(name) is { } column && Str(ownName) is { } field && RecordFields.Of(type, field) is not null
                && (own ?? OwnColumn)(field) is { } side ? $"{column} = {side}" : null);
        conditions.Add(Reader(exists, Column, userName, param));
        foreach (var (name, value) in exists["where"] as JsonObject ?? [])
            conditions.Add(Column(name) is not { } column || !IsValue(value) ? null
                : Str(value) is { } word && IsUserWord(word) ? UserWord(column, word, userName, param) : Value(column, value, param));
        if (exists[RecordWhereGroups.Under] is JsonObject under)
            conditions.Add(Column(Str(under["member"])) is { } column ? RecordWhereGroups.UnderCondition(under, column, userName, param) : null);
        if (Str(exists["expr"]) is { } expression) conditions.Add(Expression(expression, Column));
        if (On(exists[RecordRowAccess.ActiveEmployee])) conditions.Add(RecordRowAccess.ActiveEmployeeCondition(userName, param));
        return conditions.Contains(null) ? Never
            : $"EXISTS (SELECT 1 FROM {member.Table} w_m WHERE {string.Join(" AND ", conditions.Where(c => c != Always))})";

        string OwnColumn(string field) => RecordSql.Column(type, field) is var column && column.StartsWith('[') ? $"{RecordSql.Quoted(type.Key)}.{column}"
            : column;
    }

    private const string Always = "1 = 1";

    /// <summary>The table of the member rows and the column of each of its names; null when the member is no model and no mapped entity.</summary>
    private static (string Table, Func<string?, string?> Column)? MemberTable(JsonObject exists, Func<string, AdoptedTable?> entity)
    {
        if (Str(exists["entity"]) is { } name)
            return entity(name) is { } table ? (table.Table, n => n is null ? null : table.Columns.GetValueOrDefault(n)) : null;
        return Str(exists["model"]) is { } model && RecordSql.IsModel(model) ? (RecordSql.Quoted(model), RecordRowAccess.ModelColumns(model)) : null;
    }

    /// <summary>The user column of a membership names the reader, or somebody who handed their work to the reader; always true without a user column, null when
    /// it is not set up.</summary>
    private static string? Reader(JsonObject exists, Func<string?, string?> column, string? userName, Func<object?, string> param)
    {
        if (new[] { ByUser, ByUserId, ByEmployee, RecordWhereGroups.Department }.FirstOrDefault(k => exists[k] is not null) is not { } key) return Always;
        if (userName is null || column(Str(exists[key])) is not { } user) return null;
        if (key == ByUser) return $"{user} = {param(userName)}";
        if (RecordWhereGroups.UserCondition(exists, userName, param) is not { } who) return null;
        return key switch
        {
            ByUserId => $"{user} IN (SELECT w_u.[Id] FROM [AspNetUsers] w_u WHERE {who})",
            ByEmployee => $"{user} IN (SELECT w_u.[EmployeeId] FROM [AspNetUsers] w_u WHERE {who} AND w_u.[EmployeeId] IS NOT NULL)",
            _ => $"{user} IN (SELECT w_e.[DepartmentId] FROM [Employees] w_e INNER JOIN [AspNetUsers] w_u ON w_u.[EmployeeId] = w_e.[EmployeeId] WHERE {who})",
        };
    }

    /// <summary>A condition over the member row in the expression language, such as a due date that has passed; null when it cannot be read in SQL.</summary>
    private static string? Expression(string text, Func<string?, string?> column)
    {
        if (!ExpressionCompiler.TryCompile(text, out var compiled, out _, ["row"])) return null;
        try { return "(" + compiled.ToSql(n => column(n) is { } c ? (c, false) : null, Clock.Now).Item1 + ")"; }
        catch (ExpressionException) { return null; }   // the check of the definition says why; here the membership keeps no row
    }
}
