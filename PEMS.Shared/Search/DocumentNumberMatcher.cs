using System.Text.RegularExpressions;

namespace PEMS.Shared.Search;

/// <summary>Matches a document number that carries a revision ("PID-1005-Rev2", "PID-1005-02") with the DocumentNo without it ("PID-1005"); revisions are
/// kept in DocumentRevision. Three steps, the most exact first: equal; equal after an explicit Rev or Revision suffix is removed (only when the word is
/// there, as a number may end in digits by itself); one the beginning of the other, the most similar first.</summary>
public static class DocumentNumberMatcher
{
    private static readonly Regex RevisionKeywordSuffix = new(
        @"[\s\-_/]*REV(?:ISION)?\.?\s*[A-Z0-9]{1,3}$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Removes a written revision from the end of a number (only when the word Rev or Revision is really there).
    /// </summary>
    public static string StripRevisionKeyword(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return raw ?? "";

        var cleaned = RevisionKeywordSuffix.Replace(raw.Trim(), "").TrimEnd('-', '_', '/', ' ');
        return string.IsNullOrWhiteSpace(cleaned) ? raw.Trim() : cleaned;
    }

    /// <summary>
    /// Compares two numbers without choosing among candidates, for when every match must be kept (such as all equipment that names a document as its P&amp;ID),
    /// not only the best one.
    /// </summary>
    public static bool IsMatch(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;

        var an = a.Trim();
        var bn = b.Trim();

        if (string.Equals(an, bn, StringComparison.OrdinalIgnoreCase)) return true;

        var aStripped = StripRevisionKeyword(an);
        var bStripped = StripRevisionKeyword(bn);
        if (string.Equals(aStripped, bStripped, StringComparison.OrdinalIgnoreCase)) return true;

        return an.StartsWith(bn, StringComparison.OrdinalIgnoreCase) || bn.StartsWith(an, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The best match among the candidates; null when none matches, not even by its beginning.
    /// </summary>
    public static T? FindBestMatch<T>(IReadOnlyList<T> candidates, string? target, Func<T, string?> numberSelector)
        where T : class
    {
        if (candidates.Count == 0 || string.IsNullOrWhiteSpace(target)) return null;

        var t = target.Trim();

        // step 1: equal
        var exact = candidates.FirstOrDefault(c =>
            string.Equals(numberSelector(c)?.Trim(), t, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        // step 2: equal without the written revision
        var tStripped = StripRevisionKeyword(t);
        if (!string.Equals(tStripped, t, StringComparison.OrdinalIgnoreCase))
        {
            var strippedMatch = candidates.FirstOrDefault(c =>
                string.Equals(StripRevisionKeyword(numberSelector(c)), tStripped, StringComparison.OrdinalIgnoreCase));
            if (strippedMatch != null) return strippedMatch;
        }

        // step 3: one begins with the other; when several do, the most similar wins ("PID-100" and "PID-1005" both begin with "PID-100")
        var prefixMatches = candidates
            .Where(c =>
            {
                var cn = numberSelector(c)?.Trim();
                if (string.IsNullOrWhiteSpace(cn)) return false;
                return cn.StartsWith(t, StringComparison.OrdinalIgnoreCase) || t.StartsWith(cn, StringComparison.OrdinalIgnoreCase);
            })
            .OrderByDescending(c => SearchScoring.ComputeFieldScore(numberSelector(c), t))
            .ToList();

        return prefixMatches.FirstOrDefault();
    }
}
