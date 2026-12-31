using System.Globalization;
using Microsoft.AspNetCore.Components;
using PEMS.UI.Abstractions;

namespace PEMS.UI.Components;

/// <summary>How the value of one field of a record is read and drawn.</summary>
public partial class PemsRecordView
{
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
            if (LocalAddress.Is(href) && !href.EndsWith('='))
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
            if (f.EmptyLabel is not null && !string.IsNullOrWhiteSpace(f.EmptyHref) && Merge(f.EmptyHref) is { } emptyHref
                && LocalAddress.Is(emptyHref) && !emptyHref.EndsWith('='))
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
        raw = Titled(f.Labels, raw) ?? raw;
        switch (f.Type)
        {
            case "bool":
                b.AddContent(1, Locale.Text(string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) ? Options.Texts.Yes : Options.Texts.No));
                break;
            case "badge":
                b.OpenElement(2, "span");
                b.AddAttribute(3, "class", "badge pems-badge--neutral");
                var word = Locale.Stored(raw);
                if (BadgeIcon.Of(Tone.Neutral, word) is { } icon) b.AddMarkupContent(4, $"<i class=\"bi {icon}\" aria-hidden=\"true\"></i>");
                b.AddContent(5, word);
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
            case "file":   // the value is the key of its storage, no text for a reader
                b.AddContent(23, Locale.Text(DefaultTexts.RowActionLabel("file")!));
                break;
            case "html" when Services.GetService(typeof(IStoredMarkup)) is IStoredMarkup markup:   // without a cleaner it is text like any other
                var clean = markup.Clean(raw);
                // a table in it scrolls by itself, the page never does
                b.AddMarkupContent(12, clean.Contains("<table", StringComparison.OrdinalIgnoreCase) ? $"<div class=\"table-responsive\">{clean}</div>" : clean);
                break;
            case "image" when LocalAddress.Is(raw):
                b.OpenElement(13, "img");
                b.AddAttribute(14, "class", "pems-ws-preview-img");
                b.AddAttribute(15, "src", raw);
                b.AddAttribute(16, "alt", Locale.Text(f.Label));
                b.CloseElement();
                break;
            default:
                b.AddContent(11, Locale.Stored(raw));
                break;
        }
    };
}
