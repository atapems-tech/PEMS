namespace PEMS.Application.Expressions;

/// <summary>The values an effect writes as the rows people fill in (field, where the value comes from, the value), and the expressions they say.</summary>
public static class ValueRows
{
    /// <summary>What the value of an effect may read.</summary>
    public static readonly string[] Roots = ["record", "user", "posted", "step", "row"];

    /// <summary>The value of the field that points to the record of the step.</summary>
    public const string ThisRecord = "record.id";

    /// <summary>The expression of each row's field, null for a row that empties its field.</summary>
    public static IReadOnlyList<KeyValuePair<string, string?>> Read(string? lines)
        => ConditionRows.FromLines(lines).Select(row => KeyValuePair.Create(row.Field, Expression(row.Operator, row.Value))).ToList();

    private static string? Expression(string from, string value) => from switch
    {
        "nothing" => null,
        "now" => "now()",
        "this" => ThisRecord,
        "user" => "user.name",
        "employee" => "user.employee",
        "field" => ConditionRows.OfRecord(value),
        "posted" => "posted." + value,
        "expression" => value,
        _ => ConditionRows.Quoted(value),
    };
}
