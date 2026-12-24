using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.AI.Parser;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1086: a staged import whose file is a PDF instead of a workbook. The profile property <c>textRows</c> <c>{ field, pattern, upper, include }</c> says how its text becomes rows: every
/// different text that matches the regular expression <c>pattern</c> is one row with that text in <c>field</c>, in alphabetical order (<c>upper</c>: in capitals). <c>include: false</c> stages the
/// rows not chosen yet, so the reviewer picks the ones to commit (a scan guesses). The rest of the profile (lookups, existing rows, values of a new row, permissions) works as for a workbook.
/// </summary>
public static class StagedImportTextRows
{
    public const string Extension = ".pdf";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("import.profile.textRows");

    /// <summary>The <c>textRows</c> of a profile: null for a workbook profile.</summary>
    public sealed record Spec(string Field, string Pattern, bool Upper, bool Include)
    {
        public static Spec? From(JsonObject? profile)
            => profile?["textRows"] is JsonObject o && EntityJson.Str(o["field"]) is { } field && EntityJson.Str(o["pattern"]) is { } pattern
                ? new Spec(field, pattern, On(o["upper"], false), On(o["include"], true)) : null;

        private static bool On(JsonNode? node, bool otherwise) => node is JsonValue v && v.TryGetValue<bool>(out var on) ? on : otherwise;
    }

    public static void Validate(JsonNode? node, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new("/textRows", "wrong-type", "Def_Err_Type", "textRows is { field, pattern, upper, include }.")); return; }
        foreach (var x in o) if (!Allowed.Contains(x.Key)) errors.Add(new("/textRows/" + x.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{x.Key}' is not a property of textRows."));
        if (EntityJson.Str(o["field"]) is not { } field) errors.Add(new("/textRows/field", "required", "Def_Err_Required", "textRows names the field a found text fills."));
        else RecordFields.CheckNames([field], "/textRows/field", errors);
        if (EntityJson.Str(o["pattern"]) is not { Length: > 0 and <= 300 } pattern || !Compiles(pattern))
            errors.Add(new("/textRows/pattern", "wrong-type", "Def_Err_Type", "pattern is a regular expression (at most 300 characters) without look-around or back references."));
        foreach (var flag in new[] { "upper", "include" })
            if (o[flag] is { } given && !(given is JsonValue v && v.TryGetValue<bool>(out _))) errors.Add(new("/textRows/" + flag, "wrong-type", "Def_Err_Type", flag + " is true or false."));
    }

    /// <summary>The rows of the text: the different matches in order; a pattern without matches gives none.</summary>
    public static IReadOnlyList<StagedImportClassifier.SourceRow> Rows(Spec spec, string? text)
        => string.IsNullOrWhiteSpace(text) ? [] : Expression(spec.Pattern).Matches(text).Select(m => spec.Upper ? m.Value.ToUpperInvariant() : m.Value)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select((found, i) => new StagedImportClassifier.SourceRow("", i + 1, new Dictionary<string, string?>(StringComparer.Ordinal) { [spec.Field] = found })).ToList();

    /// <summary>The text of an uploaded PDF, by the platform's own extractor; it reads a file on the disk, so the bytes stand there for the time of the call.</summary>
    public static async Task<string?> TextAsync(IEnumerable<ITextExtractor> extractors, byte[] bytes, CancellationToken ct)
    {
        if (extractors.FirstOrDefault(x => x.CanHandle(Extension)) is not { } extractor) return null;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + Extension);
        try
        {
            await File.WriteAllBytesAsync(path, bytes, ct);
            return (await extractor.ExtractAsync(path)).FullText;
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private static Regex Expression(string pattern) => new(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, Limit);

    private static bool Compiles(string pattern)
    {
        try { _ = Expression(pattern); return true; }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return false; }
    }
}
