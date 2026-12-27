using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

// Two where operators for a typed code (a part number, a tag, a drawing number), compared as people read it: without case and without the separators space - /.
// _.
public static class RecordCodeKey
{
    public const string Equal = "codeEq", Has = "codeHas";
    public const string Separators = " -/._";
    public const int MinHas = 2;

    /// <summary>The key of a typed code: the separators out, upper case.</summary>
    public static string Of(string? text) => new string((text ?? "").Where(c => !Separators.Contains(c)).ToArray()).ToUpperInvariant();

    /// <summary>The same key of a column, worked out by the database.</summary>
    public static string Sql(string column)
    {
        var sql = column;
        foreach (var separator in Separators) sql = $"REPLACE({sql}, N'{separator}', N'')";
        return $"UPPER({sql})";
    }

    public static string Condition(string op, string column, JsonNode? typed, Func<object?, string> param)
    {
        var key = Of(Str(typed));
        if (key.Length == 0 || (op == Has && key.Length < MinHas)) return "1 = 0";
        return op == Equal ? $"{Sql(column)} = {param(key)}" : $"{Sql(column)} LIKE {param(RecordSql.Like(key, true, true))} ESCAPE '\\'";
    }
}
