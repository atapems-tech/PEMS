using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Web.Definitions;

/// <summary>The text helpers of the staged import: the lines of a CSV file, the named normalizers and the preview template. Pure.</summary>
public static class StagedImportParser
{
    private static readonly Regex MultiSpace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>RFC 4180 CSV parser supporting quoted fields, embedded separators, escaped quotes ("") and CRLF/LF newlines. A <paramref name="strict"/> read
    /// refuses a quote that is never closed and keeps the empty lines, so a line is told by its number.</summary>
    public static List<List<string>> ParseCsvRows(TextReader reader, int maxLines, char separator = ',', bool strict = false)
    {
        var rows = new List<List<string>>();
        var current = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        int ch;
        while ((ch = reader.Read()) != -1)
        {
            var c = (char)ch;
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (reader.Peek() == '"') { reader.Read(); field.Append('"'); }
                    else inQuotes = false;
                }
                else field.Append(c);
                continue;
            }
            if (c == '"' && field.Length == 0) { inQuotes = true; continue; }
            if (c == separator) { current.Add(field.ToString()); field.Clear(); continue; }
            if (c == '\r' || c == '\n')
            {
                if (c == '\r' && reader.Peek() == '\n') reader.Read();
                current.Add(field.ToString());
                field.Clear();
                if (strict || current.Count > 1 || current[0].Length > 0) rows.Add(current);
                current = new List<string>();
                if (rows.Count > maxLines) break;
                continue;
            }
            field.Append(c);
        }
        if (strict && inQuotes) throw new FormatException(T("در CSV گیومه‌ای باز مانده است.", "The CSV has a quote that is never closed."));
        if (field.Length > 0 || current.Count > 0)
        {
            current.Add(field.ToString());
            if (current.Count > 1 || current[0].Length > 0) rows.Add(current);
        }
        return rows;
    }

    /// <summary>Applies a named normalizer: trim, upper, lower, collapse-spaces, compact, trim-end:{characters}, date, number, capture:{regex} (or
    /// comma-separated combination; a capture pattern is the last step, so it may hold commas).</summary>
    public static string Normalize(string value, string? spec)
    {
        if (string.IsNullOrEmpty(spec)) return value.Trim();
        var result = value;
        // capture:<regex> takes the rest of the spec, the steps before it run first
        var captureAt = spec.IndexOf(StagedImportUse.CapturePrefix, StringComparison.OrdinalIgnoreCase);
        var capture = captureAt >= 0 ? spec[(captureAt + StagedImportUse.CapturePrefix.Length)..] : null;
        if (captureAt >= 0) spec = spec[..captureAt];
        foreach (var step in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result = step.ToLowerInvariant() switch
            {
                "date" => StagedImportUse.DateText(result),   // a date text as ISO (a Jalali year/month/day too)
                "number" => StagedImportUse.NumberText(result),   // a number text without group marks
                "trim" => result.Trim(),
                "upper" => result.ToUpperInvariant(),
                "lower" => result.ToLowerInvariant(),
                "collapse-spaces" => MultiSpace.Replace(result.Trim(), " "),
                // a word written with or without spaces, dashes or half spaces
                "compact" => string.Concat(result.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '_' or '\u200c'))),
                // "trim-end:*" drops a trailing mark
                _ when step.StartsWith("trim-end:", StringComparison.OrdinalIgnoreCase) => result.TrimEnd(step["trim-end:".Length..].ToCharArray()),
                _ => result,
            };
        }
        return capture is null ? result : StagedImportUse.Capture(result, capture);
    }

    public static string BuildIdentityKey(IReadOnlyDictionary<string, object?> row, IReadOnlyList<string> keyFields)
    {
        if (keyFields.Count == 0) return "";
        return string.Join("|", keyFields.Select(f =>
        {
            var v = row.GetValueOrDefault(f);
            var s = v is null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
            return MultiSpace.Replace(s.Trim(), " ").ToLowerInvariant();
        }));
    }

    /// <summary>Renders a simple <c>{field}</c> preview template over a staged row.</summary>
    public static string FormatTemplate(string? template, IReadOnlyDictionary<string, object?> row)
    {
        if (string.IsNullOrWhiteSpace(template)) return "";
        var text = template;
        foreach (var (k, v) in row)
            text = text.Replace("{" + k + "}", v is null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "", StringComparison.Ordinal);
        return text.Trim();
    }
}
