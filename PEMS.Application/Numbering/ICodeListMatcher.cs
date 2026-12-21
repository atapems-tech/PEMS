namespace PEMS.Application.Numbering;

/// <summary>The row of a code list that a raw text fits: its key and its code.</summary>
public sealed record CodeListMatch(int Id, string Code);

/// <summary>
/// SCRUM-1250 (wave 2g): finds the row of a code list that fits a raw text (a short code, an alias, a name) by a NAMED matcher. The matchers are data, the <c>codeMatchers</c> group of the module
/// settings (<see cref="PEMS.Application.Definitions.ModuleSettings.CodeMatchers"/>): each names the entity of the list, its code, name, alias and active properties and the steps tried in order
/// (code, alias, name, near, contains). One engine serves the number patterns (<c>{code:matcher}</c>) and the imports; no list is named in C#. The active rows are read once per instance.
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
}
