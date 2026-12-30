using System.Text;

namespace PEMS.Shared.Search;

/// <summary>Ranking and highlighting for the global search, free of any database, so every layer can use it. The tolerance of typing errors is a light one,
/// in memory, over the rows the database already found
/// (Levenshtein, 1 or 2 letters); it does not replace a real search engine.</summary>
public static class SearchScoring
{
    public const int ScoreExactMatch = 100;
    public const int ScoreStartsWith = 80;
    public const int ScoreContains = 50;
    public const int ScoreFuzzy = 30;

    /// <summary>
    /// How well the value of a field matches the search text; more is better, 0 is no match, not even a fuzzy one.
    /// </summary>
    public static int ComputeFieldScore(string? fieldValue, string query)
    {
        if (string.IsNullOrWhiteSpace(fieldValue) || string.IsNullOrWhiteSpace(query))
            return 0;

        var value = fieldValue.Trim();
        var q = query.Trim();

        if (string.Equals(value, q, StringComparison.OrdinalIgnoreCase))
            return ScoreExactMatch;

        if (value.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            return ScoreStartsWith;

        if (value.Contains(q, StringComparison.OrdinalIgnoreCase))
            return ScoreContains;

        // fuzzy only for a short text (up to 25 characters) with few edits: Levenshtein over long texts for every row is too slow
        if (q.Length is >= 2 and <= 25 && value.Length <= 60)
        {
            var maxAllowedDistance = q.Length <= 4 ? 1 : 2;
            if (LevenshteinDistance(value.ToLowerInvariant(), q.ToLowerInvariant()) <= maxAllowedDistance)
                return ScoreFuzzy;
        }

        return 0;
    }

    /// <summary>
    /// The best weighted score over several fields (such as TagNumber 1.0 and Description 0.6): a weaker match on an important field can win over a strong
    /// match on a less important one.
    /// </summary>
    public static int ComputeWeightedScore(string query, params (string? Value, double Weight)[] fields)
    {
        var best = 0.0;
        foreach (var (value, weight) in fields)
        {
            var raw = ComputeFieldScore(value, query);
            var weighted = raw * weight;
            if (weighted > best) best = weighted;
        }
        return (int)Math.Round(best);
    }

    /// <summary>
    /// Marks the search text inside the text with &lt;mark&gt;, without regard to case. Without a match (such as a fuzzy one) the text comes back unchanged.
    /// </summary>
    public static string Highlight(string? text, string query)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        if (string.IsNullOrWhiteSpace(query)) return System.Net.WebUtility.HtmlEncode(text);

        var idx = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return System.Net.WebUtility.HtmlEncode(text);

        var sb = new StringBuilder();
        sb.Append(System.Net.WebUtility.HtmlEncode(text[..idx]));
        sb.Append("<mark>");
        sb.Append(System.Net.WebUtility.HtmlEncode(text.Substring(idx, query.Length)));
        sb.Append("</mark>");
        sb.Append(System.Net.WebUtility.HtmlEncode(text[(idx + query.Length)..]));

        return sb.ToString();
    }

    private static int LevenshteinDistance(string a, string b)
    {
        var lenA = a.Length;
        var lenB = b.Length;
        var d = new int[lenA + 1, lenB + 1];

        for (var i = 0; i <= lenA; i++) d[i, 0] = i;
        for (var j = 0; j <= lenB; j++) d[0, j] = j;

        for (var i = 1; i <= lenA; i++)
        {
            for (var j = 1; j <= lenB; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(
                    Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                    d[i - 1, j - 1] + cost);
            }
        }

        return d[lenA, lenB];
    }
}
