namespace PEMS.Application.Numbering;

/// <summary>The row of a code list that a raw text fits: its key and its code.</summary>
public sealed record CodeListMatch(int Id, string Code);

/// <summary>
/// finds the row of a code list that fits a raw text (a short code, an alias, a name) by a NAMED matcher. The matchers are data, the <c>codeMatchers</c> group
/// of the module settings (<see cref="PEMS.Application.Definitions.ModuleSettings.CodeMatchers"/>): each names the entity of the list, its code, name, alias
/// and active properties and the steps tried in order (code, alias, name, near, contains). One engine serves the number patterns (<c>{code:matcher}</c>) and
/// the imports; no list is named in C#. The active rows are read once per instance.
/// </summary>
public interface ICodeListMatcher
{
    /// <summary>Whether a matcher of that key is defined (and its list can be read).</summary>
    Task<bool> IsDefinedAsync(string key, CancellationToken ct = default);

    /// <summary>The row the matcher finds for the raw text, or null (an empty text, no such matcher or no row fits).</summary>
    Task<CodeListMatch?> MatchAsync(string key, string? raw, CancellationToken ct = default);
}

/// <summary>The steps a code-list matcher can try, in the order a definition names them (see <see cref="ICodeListMatcher"/>).</summary>
public static class CodeListSteps
{
    public static readonly IReadOnlyList<string> All = ["code", "alias", "name", "near", "contains"];

    /// <summary>
    /// The <c>near</c> test: the text starts with the code, or the name holds the text, or the text holds the name. An empty code or name never fits (an empty
    /// string starts and is held by every text), so a row with no code or no name is not taken for a match of everything. The one predicate of the matcher and
    /// of the staged import's loose match.
    /// </summary>
    public static bool Near(string? code, string? name, string? text)
    {
        var t = (text ?? "").Trim().ToUpperInvariant();
        if (t.Length == 0) return false;
        return (!string.IsNullOrEmpty(code) && t.StartsWith(code, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(name)
                && (name.ToUpperInvariant().Contains(t, StringComparison.Ordinal) || t.Contains(name.ToUpperInvariant(), StringComparison.Ordinal)));
    }
}
