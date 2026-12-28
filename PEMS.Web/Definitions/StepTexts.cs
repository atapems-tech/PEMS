using System.Text.RegularExpressions;

namespace PEMS.Web.Definitions;

// the step value source "text:...", a line of text composed from the posted values and from what the earlier steps returned:
//   "values": { "details": "text:{quantity} into batch {batch.batch-number}" }
// {name} is the posted value of that name, {as.key} the value the earlier step `as` returned under `key`; one that has no value reads empty. It is for a step
// that writes a line about the action itself (a log row); a value that decides anything stays a field:, step: or literal: source.

/// <summary>The pure parts of the <c>text:</c> source of <c>action.steps</c>.</summary>
public static class StepTexts
{
    public const string Prefix = "text:";
    public const int MaxLength = 500;
    private static readonly Regex Placeholder = new(@"\{([A-Za-z][A-Za-z0-9_]*)(?:\.([A-Za-z0-9][A-Za-z0-9_.-]*))?\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool Is(string? source) => source is not null && source.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Whether the text after the prefix has a length a log line may have (1 to <see cref="MaxLength"/>).</summary>
    public static bool Fits(string source) => source.Length > Prefix.Length && source.Length <= Prefix.Length + MaxLength;

    /// <summary>The names of the earlier steps the placeholders of <paramref name="source"/> read, each once.</summary>
    public static IReadOnlyList<string> Steps(string source)
        => Placeholder.Matches(source[Prefix.Length..]).Where(m => m.Groups[2].Success).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>The text with its placeholders filled in from <paramref name="posted"/> ({name}) and <paramref name="returned"/> ({as.key}); a missing value is
    /// empty.</summary>
    public static string Compose(string source, IReadOnlyDictionary<string, string?> posted, IReadOnlyDictionary<string, string?> returned)
        => Placeholder.Replace(source[Prefix.Length..],
            m => (m.Groups[2].Success ? returned.GetValueOrDefault(m.Groups[1].Value + "." + m.Groups[2].Value) : posted.GetValueOrDefault(m.Groups[1].Value))
            ?? "");
}
