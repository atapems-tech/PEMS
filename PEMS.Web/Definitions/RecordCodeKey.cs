using System.Text.Json.Nodes;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): two where operators for a typed code (a part number, a tag, a drawing number), compared as people read it: without case and without the separators
// space - / . _ . The same key is worked out for the typed text here and for the column in the database.
//
//   "part-number": { "codeEq": "param:code" }     the field holds the same code ("ab-12/3" finds "AB12.3")
//   "part-number": { "codeHas": "param:q" }       the code of the field holds the typed code; a typed key shorter than 2 characters finds no row
//
// An empty typed key finds no row. Only on a text field.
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

    /// <summary>The condition of one operator on <paramref name="column"/>; <paramref name="param"/> binds a value and gives its name.</summary>
    public static string Condition(string op, string column, JsonNode? typed, Func<object?, string> param)
    {
        var key = Of(EntityJson.Str(typed));
        if (key.Length == 0 || (op == Has && key.Length < MinHas)) return "1 = 0";
        return op == Equal ? $"{Sql(column)} = {param(key)}" : $"{Sql(column)} LIKE {param(RecordSql.Like(key, true, true))} ESCAPE '\\'";
    }
}
