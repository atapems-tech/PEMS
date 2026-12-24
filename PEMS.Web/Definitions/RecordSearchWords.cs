using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): "searchWords": true on a record grid: the search text is read as words (split on space, dash, underscore, slash, dot, comma and the zero-width non-joiner);
// a row is kept when every word is found in one of the searched columns, and the same separators are ignored in the column, so "pump no flow" finds the code PUMP_NO_FLOW.
// A text without a letter or digit searches nothing (every row stays). Without the input the search is the plain "contains" of before.
public static class RecordSearchWords
{
    public const string Key = "searchWords";
    public const int MaxWords = 8;
    private static readonly char[] Separators = [' ', '-', '_', '/', '.', ',', '‌'];

    /// <summary>The words of a search text: split on the separators, each reduced to its letters and digits in lower case, the empty ones left out, at most <see cref="MaxWords"/>.</summary>
    public static IReadOnlyList<string> Split(string? text)
        => (text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => new string(word.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant())
            .Where(word => word.Length > 0).Take(MaxWords).ToList();

    /// <summary>The SQL value of a column in lower case without the separators.</summary>
    public static string Bare(string column)
    {
        var sql = $"LOWER({column})";
        foreach (var separator in Separators) sql = separator == '‌' ? $"REPLACE({sql}, NCHAR(8204), N'')" : $"REPLACE({sql}, N'{separator}', N'')";
        return sql;
    }

    public static bool On(string? parameter) => string.Equals(parameter, "true", StringComparison.OrdinalIgnoreCase);

    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Key] is { } words && !(words is JsonValue v && v.TryGetValue<bool>(out _)))
            errors.Add(new("/" + Key, "wrong-type", "Def_Err_Type", "searchWords is true or false: every word of the search text is found in one of the searched columns, separators ignored."));
    }
}
