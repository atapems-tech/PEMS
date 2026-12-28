namespace PEMS.UI.Abstractions;

/// <summary>The mask of a field (SCRUM-386): the same rule shapes the text in the browser (pems-mask.js) and cleans the value on the server, so what is
/// stored never carries separators.</summary>
public static class FieldMask
{
    /// <summary>The value as stored: Persian and Arabic digits become Latin, then only letters and digits are kept.</summary>
    public static string Canonical(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? "";
        var s = value.Normalize(System.Text.NormalizationForm.FormKC);
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is >= '\u06F0' and <= '\u06F9') sb.Append((char)('0' + (c - '\u06F0')));
            else if (c is >= '\u0660' and <= '\u0669') sb.Append((char)('0' + (c - '\u0660')));
            else if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        return sb.ToString();
    }

    public static bool IsAllDigits(string mask) => mask.Length > 0 && mask.All(c => c == '9' || !char.IsLetterOrDigit(c) && c != 'A' && c != '*');
}
