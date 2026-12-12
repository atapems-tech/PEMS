using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-1298 (E2 IB7a): rich text on a model field.
//   { "slug": "body", "type": "text", "multiline": true, "format": "html", "images": true }
// A field with format html holds the HTML of the editor (Quill, pems-rte.js). The posted value is untrusted: on every record write it is cleaned by
// IRichTextSanitizerService (RichTextSanitizerService, the sanitizer of forms and letters, reused as it is: tag, attribute and css allow-lists, http/https/
// mailto and relative addresses only, only the ql-* editor classes, noopener on links that open a new window). An editor with no text and no picture
// ("<p><br></p>") is stored as empty, so a required check sees it as missing: the rule of FormValueSanitizer. A relative /Files/Image/... address (the GET
// address of an editor image, as letters embed it) stays. Every other field is stored exactly as posted. The grid shows the plain text of the value.
// Pure: nothing is registered here. RecordWrites calls Clean and ModelDefaults.Grid calls PlainText through the binding PR (A13); the editor.image
// handler is IB7b.

/// <summary>The rich-text step of a model record write: sanitize a <c>format: html</c> field, apply the empty-editor rule, and give its plain text.</summary>
public static class RecordHtml
{
    /// <summary>The value of a field's <c>format</c> that marks it as rich text.</summary>
    public const string Format = "html";

    /// <summary>True when a field's <c>format</c> is <c>html</c>.</summary>
    public static bool IsHtml(string? format) => string.Equals(format, Format, StringComparison.OrdinalIgnoreCase);

    /// <summary>The value to store for a field with the given <c>format</c>: cleaned rich text for <c>html</c>, else the value as posted.</summary>
    public static string? Clean(IRichTextSanitizerService sanitizer, string? format, string? value)
        => IsHtml(format) ? Clean(sanitizer, value) : value;

    /// <summary>The sanitized HTML to store; empty when the editor holds no text and no picture.</summary>
    public static string Clean(IRichTextSanitizerService sanitizer, string? html)
    {
        ArgumentNullException.ThrowIfNull(sanitizer);
        var clean = sanitizer.Sanitize(html);
        if (clean.Length == 0) return clean;
        // "<p><br></p>" is what an empty editor posts
        var hasText = sanitizer.ToPlainText(clean).Length > 0;
        return hasText || clean.Contains("<img", StringComparison.OrdinalIgnoreCase) ? clean : string.Empty;
    }

    /// <summary>Cleans, in place, the posted string value of each of <paramref name="htmlFields"/> that <paramref name="row"/> carries; every other value is left as posted.</summary>
    public static void Clean(IRichTextSanitizerService sanitizer, IEnumerable<string> htmlFields, IDictionary<string, object?> row)
    {
        ArgumentNullException.ThrowIfNull(sanitizer);
        ArgumentNullException.ThrowIfNull(htmlFields);
        ArgumentNullException.ThrowIfNull(row);
        foreach (var field in htmlFields)
        {
            if (!row.TryGetValue(field, out var value)) continue;
            if (value is null or string) row[field] = Clean(sanitizer, (string?)value);
        }
    }

    /// <summary>True when the value, once cleaned, is empty (what a required check reads).</summary>
    public static bool IsEmpty(IRichTextSanitizerService sanitizer, string? html) => Clean(sanitizer, html).Length == 0;

    /// <summary>The plain text of a stored or posted value (the grid column, exports): cleaned first, then the tags removed and the lines kept.</summary>
    public static string PlainText(IRichTextSanitizerService sanitizer, string? html)
    {
        ArgumentNullException.ThrowIfNull(sanitizer);
        return sanitizer.ToPlainText(sanitizer.Sanitize(html));
    }
}
