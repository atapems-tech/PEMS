using System.Text.Json;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-939, G-12 (owner decision 2026-12-03): every form chooses where a link to it opens, its own page (the default, as at the baseline) or the shared form
/// dialog (<c>"openIn": "dialog"</c> in the form definition). The layout writes the keys of the dialog forms on <c>&lt;body data-pems-dialog-forms&gt;</c>; the grid
/// script opens a dialog only for a link to one of them (or a link with its own modal flag). The list is worked out again only when a published form changes.
/// </summary>
public static class FormOpenTargets
{
    /// <summary>The value of <c>openIn</c> that opens the form in the dialog.</summary>
    public const string Dialog = "dialog";

    private static (string Version, string Keys) _cache = ("", "");

    /// <summary>The keys of the published forms that open in the dialog, separated by spaces, in ordinal order; empty when there are none or the store cannot answer.</summary>
    public static async Task<string> DialogFormsAsync(IDefinitionStore store, CancellationToken ct = default)
    {
        IReadOnlyList<PublishedDefinition> forms;
        try { forms = await store.ListPublishedAsync("form", "core", ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return ""; }   // the page still renders; every form then opens as a page

        var version = string.Join('|', forms.Select(f => f.Key + ":" + f.ContentHash));
        var cached = _cache;
        if (cached.Version == version) return cached.Keys;

        var keys = new List<string>();
        foreach (var form in forms)
            if (OpensInDialog(form.PayloadJson)) keys.Add(form.Key);
        keys.Sort(StringComparer.Ordinal);
        var joined = string.Join(' ', keys);
        _cache = (version, joined);
        return joined;
    }

    /// <summary>True when a form payload says <c>"openIn": "dialog"</c>; any other value, a missing one or a payload that is not JSON keeps the page.</summary>
    public static bool OpensInDialog(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("openIn", out var v)
                && v.ValueKind == JsonValueKind.String
                && string.Equals(v.GetString(), Dialog, StringComparison.Ordinal);
        }
        catch (JsonException) { return false; }
    }
}
