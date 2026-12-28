using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>How the value of one field of a record is read and drawn.</summary>
public partial class PemsRecordView
{
    private static List<Dictionary<string, string?>> ParseChipItems(string? json)
    {
        var list = new List<Dictionary<string, string?>>();
        if (string.IsNullOrWhiteSpace(json) || !json.TrimStart().StartsWith('[')) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var d = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in el.EnumerateObject())
                    d[prop.Name] = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : prop.Value.ToString();
                list.Add(d);
            }
        }
        catch (JsonException) { }
        return list;
    }

    private RenderFragment ShowField(RecordField f) => b =>
    {
        var raw = f.Template is null ? Options.Values?.GetValueOrDefault(f.Key) : Merge(f.Template);
        if (f.Template is not null && raw is not null && !string.Equals(f.Type, "image", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw.Trim();
            if (raw == "/") raw = "";
            else if (raw.EndsWith(" /", StringComparison.Ordinal)) raw = raw + " " + Locale.Text(Options.Texts.Empty);
            else if (raw.StartsWith("/ ", StringComparison.Ordinal)) raw = Locale.Text(Options.Texts.Empty) + " " + raw;
        }
        if (!string.IsNullOrWhiteSpace(f.HrefTemplate) && !string.IsNullOrWhiteSpace(raw))
        {
            var href = Merge(f.HrefTemplate);
            if (!string.IsNullOrWhiteSpace(href) && !href.EndsWith("=", StringComparison.Ordinal))
            {
                b.OpenElement(0, "a");
                b.AddAttribute(1, "href", href);
                b.AddAttribute(2, "class", "pems-ws-link");
                if (f.Modal) b.AddAttribute(3, "data-pems-modal", "1");
                b.AddContent(4, Show(f, raw));
                b.CloseElement();
                return;
            }
        }
        b.AddContent(0, Show(f, raw));
    };

    private RenderFragment Show(RecordField f, string? raw) => b =>
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            // R2 of the Typed Baseline: the field's own empty text, and a link to fill it (the baseline "No preview yet. Upload a file")
            b.AddContent(0, Locale.Text(f.EmptyText ?? Options.Texts.Empty));
            if (f.EmptyLabel is not null && !string.IsNullOrWhiteSpace(f.EmptyHref) && Merge(f.EmptyHref) is { Length: > 0 } emptyHref
                && emptyHref.StartsWith('/') && !emptyHref.StartsWith("//", StringComparison.Ordinal) && !emptyHref.EndsWith('='))
            {
                b.AddContent(17, " ");
                b.OpenElement(18, "a");
                b.AddAttribute(19, "href", emptyHref);
                b.AddAttribute(20, "class", "pems-ws-link");
                if (f.Modal) b.AddAttribute(21, "data-pems-modal", "1");
                b.AddContent(22, Locale.Text(f.EmptyLabel));
                b.CloseElement();
            }
            return;
        }
        switch (f.Type)
        {
            case "bool":
                b.AddContent(1, Locale.Text(string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) ? Options.Texts.Yes : Options.Texts.No));
                break;
            case "badge":
                b.OpenElement(2, "span");
                b.AddAttribute(3, "class", "badge text-bg-secondary");
                b.AddContent(4, raw);
                b.CloseElement();
                break;
            case "number" when decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var n):
                b.OpenElement(5, "span"); b.AddAttribute(6, "class", "pems-info__num"); b.AddAttribute(7, "dir", "ltr");
                    b.AddContent(8, Locale.Format(n, ValueKind.Number)); b.CloseElement();
                break;
            case "date" when DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d):
                b.AddContent(9, Locale.Format(d, ValueKind.Date));
                break;
            case "datetime" when DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt):
                b.AddContent(10, Locale.Format(dt, ValueKind.DateTime));
                break;
            case "html":   // SCRUM-830: markup the operation has already sanitized or encoded (a template body with its values put in)
                b.AddMarkupContent(12, raw);
                break;
            case "image" when raw.StartsWith("/", StringComparison.Ordinal) && !raw.StartsWith("//", StringComparison.Ordinal):
                b.OpenElement(13, "img");
                b.AddAttribute(14, "class", "pems-ws-preview-img");
                b.AddAttribute(15, "src", raw);
                b.AddAttribute(16, "alt", Locale.Text(f.Label));
                b.CloseElement();
                break;
            default:
                b.AddContent(11, raw);
                break;
        }
    };
}
