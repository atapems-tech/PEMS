using System.Globalization;
using Compiler = PEMS.Application.Expressions.ExpressionCompiler;

namespace PEMS.Application.Expressions;

/// <summary>One comparison of a condition: a field of the record, what is asked (<see cref="ConditionRows.Operators"/>) and the value as text.</summary>
public sealed record ConditionRow(string Field, string Operator, string Value);

/// <summary>A condition as rows: every row holds (<see cref="Any"/> false) or one of them does.</summary>
public sealed record RowCondition(bool Any, IReadOnlyList<ConditionRow> Rows);

/// <summary>
/// a condition over <c>record</c> as the rows field, operator, value that people fill in, and back. A condition that is more than such rows (a function, a mix
/// of and and or, another root) has no rows: it stays the text it is. The rows of a form are one line each, <c>field | operator | value</c>.
/// </summary>
public static class ConditionRows
{
    public const string Empty = "empty", Filled = "filled";

    /// <summary>What a row may ask, with its sign in the expression.</summary>
    public static readonly IReadOnlyDictionary<string, string> Operators = new Dictionary<string, string>(StringComparer.Ordinal)
        { ["is"] = "==", ["is-not"] = "!=", ["more"] = ">", ["at-least"] = ">=", ["less"] = "<", ["at-most"] = "<=", [Empty] = "", [Filled] = "" };

    /// <summary>The rows of a condition; null when it cannot be shown as rows. No condition is no rows.</summary>
    public static RowCondition? Read(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return new(false, []);
        if (!Compiler.TryCompile(expression, out var compiled, out _, ["record", "user"])) return null;
        var root = compiled!.Root;
        var word = root is Compiler.Binary { Op: "or" } ? "or" : "and";
        var rows = Parts(root, word).Select(RowOf).ToList();
        return rows.Contains(null) ? null : new(word == "or", rows.OfType<ConditionRow>().ToList());
    }

    /// <summary>The condition the rows say; <paramref name="typeOf"/> answers the type of a field, null for a name that is none. Null for no rows.</summary>
    /// <exception cref="FormatException">A row that is not complete, or a value that does not fit its field.</exception>
    public static string? Write(RowCondition condition, Func<string, string?> typeOf)
        => condition.Rows.Count == 0 ? null : string.Join(condition.Any ? " || " : " && ", condition.Rows.Select(r => Text(r, typeOf)));

    public static string ToLines(IEnumerable<ConditionRow> rows) => string.Join("\n", rows.Select(r => $"{r.Field} | {r.Operator} | {r.Value}"));

    public static IReadOnlyList<ConditionRow> FromLines(string? lines)
        => (lines ?? "").Split('\n', StringSplitOptions.TrimEntries).Where(l => l.Trim('|', ' ').Length > 0)
            .Select(l => l.Split('|', 3, StringSplitOptions.TrimEntries))
                .Select(p => new ConditionRow(p[0], p.ElementAtOrDefault(1) ?? "", p.ElementAtOrDefault(2) ?? "")).ToList();

    private static IEnumerable<Compiler.Node> Parts(Compiler.Node node, string word)
        => node is Compiler.Binary b && b.Op == word ? Parts(b.Left, word).Concat(Parts(b.Right, word)) : [node];

    private static ConditionRow? RowOf(Compiler.Node node) => node switch
    {
        Compiler.Call { Name: "isEmpty", Args: [var asked] } when FieldOf(asked) is { } field => new(field, Empty, ""),
        Compiler.Unary { Op: "not", Operand: Compiler.Call { Name: "isEmpty", Args: [var asked] } } when FieldOf(asked) is { } field => new(field, Filled, ""),
        Compiler.Binary { Right: Compiler.Literal { Value: { } value } } b when FieldOf(b.Left) is { } field
            && Operators.FirstOrDefault(o => o.Value == b.Op).Key is { } sign && Shown(value) is { } text
            => new(field, sign, text),
        _ => null,
    };

    // a value a line cannot hold (an empty text, a separator, a line break) stays in the text of the condition
    private static string? Shown(object value)
    {
        var text = value is bool on ? (on ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(text) || text != text.Trim() || text.AsSpan().IndexOfAny('|', '\n', '\r') >= 0 ? null : text;
    }

    private static string? FieldOf(Compiler.Node node) => node switch
    {
        Compiler.Member { Target: Compiler.Ident { Name: "record" } } m => m.Name,
        Compiler.Index { Target: Compiler.Ident { Name: "record" }, At: Compiler.Literal { Value: string name } } => name,
        _ => null,
    };

    private static string Text(ConditionRow row, Func<string, string?> typeOf)
    {
        if (typeOf(row.Field) is not { } type) throw new FormatException($"'{row.Field}' is not a field of the model.");
        var field = row.Field.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? "record." + row.Field : $"record['{row.Field}']";
        if (!Operators.TryGetValue(row.Operator, out var sign)) throw new FormatException($"Choose what is asked of '{row.Field}'.");
        if (row.Operator == Empty) return $"isEmpty({field})";
        if (row.Operator == Filled) return $"!isEmpty({field})";
        return $"{field} {sign} {Value(row, type)}";
    }

    private static string Value(ConditionRow row, string type)
    {
        if (row.Value.Length == 0) throw new FormatException($"Write the value '{row.Field}' is compared with.");
        switch (type)
        {
            case "number" or "decimal":
                return decimal.TryParse(row.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                    ? number.ToString(CultureInfo.InvariantCulture)
                    : throw new FormatException($"'{row.Field}' is compared with a number, not with '{row.Value}'.");
            case "bool":
                return row.Value is "true" or "false" ? row.Value : throw new FormatException($"'{row.Field}' is compared with true or false.");
            default:
                return "'" + row.Value.Replace("\\", "\\\\").Replace("'", "\\'") + "'";
        }
    }
}
